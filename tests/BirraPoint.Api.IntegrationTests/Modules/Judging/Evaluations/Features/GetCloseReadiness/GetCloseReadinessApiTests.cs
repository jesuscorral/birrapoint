using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.Modules.Judging.Evaluations.Features.GetCloseReadiness;

/// <summary>
/// Contract tests for GET /me/tables/{tableId}/close-readiness (FR-176, FR-177) and the
/// TableProgressChanged push that tells judges to fetch it again (FR-180). Each state is also closed
/// for real, so readiness and the close command cannot drift apart (SC-064).
/// </summary>
public sealed class GetCloseReadinessApiTests(ApiFactory factory) : EvaluationsApiTestBase(factory), IClassFixture<ApiFactory>
{
    private sealed record Table(Guid TableId, List<string> JudgeSubs, List<Guid> EntryIds, List<string> BlindCodes);

    private async Task<Table> SeedTableAsync(bool fixOrder = true)
    {
        using var organizer = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var competitionId = await CreateCompetitionAsync(organizer);
        var tableId = await SeedTableAsync(competitionId, $"Table {Guid.NewGuid():N}");
        var judgeIds = new List<Guid>();
        var judgeSubs = new List<string>();
        var entryIds = new List<Guid>();
        for (var i = 0; i < 2; i++)
        {
            var sub = $"judge-{Guid.NewGuid():N}";
            judgeIds.Add(await SeedJudgeAsync(competitionId, $"{sub}@brew.example", sub));
            judgeSubs.Add(sub);
            await SeedTableJudgeAsync(tableId, judgeIds[i]);
            var participantId = await SeedParticipantAsync(competitionId, $"Secret Brewer {i}", $"brewer-{Guid.NewGuid():N}@brew.example");
            entryIds.Add(await SeedBeerEntryAsync(competitionId, participantId, $"Secret Beer {i}"));
            await SeedTableSampleAsync(tableId, entryIds[i]);
        }

        await TransitionStateAsync(organizer, competitionId, "Active");
        await TransitionStateAsync(organizer, competitionId, "InEvaluation");
        if (fixOrder)
        {
            await FixOrderDirectlyAsync(tableId, judgeIds[0], entryIds);
        }

        await using var scope = Factory.Services.CreateAsyncScope();
        var codes = await scope.ServiceProvider.GetTestDb().BeerEntries
            .Where(be => entryIds.Contains(be.Id)).ToDictionaryAsync(be => be.Id, be => be.BlindCode);
        return new Table(tableId, judgeSubs, entryIds, entryIds.ConvertAll(id => codes[id]));
    }

    private static async Task SubmitAsync(HttpClient client, Guid tableId, Guid beerEntryId, object? scores = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/me/tables/{tableId}/evaluations")
        {
            Content = JsonContent.Create(new { beerEntryId, scores = scores ?? ValidScores(), comments = ValidComments() }),
        };
        request.Headers.Add("X-Idempotency-Key", $"comp:{tableId}:judge:{beerEntryId}");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static async Task<(bool CanClose, List<(string? Code, List<string?> BlindCodes)> Reasons, string Raw)> ReadinessAsync(
        HttpClient client, Guid tableId)
    {
        using var response = await client.GetAsync(Urls.Rel($"/api/v1/me/tables/{tableId}/close-readiness"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(raw);
        var reasons = document.RootElement.GetProperty("reasons").EnumerateArray()
            .Select(r => (r.GetProperty("code").GetString(),
                r.GetProperty("blindCodes").EnumerateArray().Select(c => c.GetString()).ToList()))
            .ToList();
        return (document.RootElement.GetProperty("canClose").GetBoolean(), reasons, raw);
    }

    [Fact]
    public async Task ReportsWhatOtherJudgesStillMissAndCarriesBlindCodesOnly()
    {
        var table = await SeedTableAsync();
        using var judgeA = JudgeClient(table.JudgeSubs[0]);
        using var judgeB = JudgeClient(table.JudgeSubs[1]);
        await SubmitAsync(judgeA, table.TableId, table.EntryIds[0]);
        await SubmitAsync(judgeA, table.TableId, table.EntryIds[1]);
        await SubmitAsync(judgeB, table.TableId, table.EntryIds[0]);

        var (canClose, reasons, raw) = await ReadinessAsync(judgeA, table.TableId);

        Assert.False(canClose);
        var reason = Assert.Single(reasons);
        Assert.Equal("evaluations-incomplete", reason.Code);
        Assert.Equal([table.BlindCodes[1]], reason.BlindCodes);
        Assert.DoesNotContain("Secret", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("brew.example", raw, StringComparison.OrdinalIgnoreCase);
        using var document = JsonDocument.Parse(raw);
        Assert.Equal(["canClose", "reasons"], document.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["code", "blindCodes"], document.RootElement.GetProperty("reasons")[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(HttpStatusCode.Conflict, (await CloseAsync(judgeA, table.TableId)).StatusCode);
    }

    [Fact]
    public async Task ReportsAnUnfixedOrderTogetherWithTheMissingEvaluations()
    {
        var table = await SeedTableAsync(fixOrder: false);
        using var judge = JudgeClient(table.JudgeSubs[0]);

        var (canClose, reasons, _) = await ReadinessAsync(judge, table.TableId);

        Assert.False(canClose);
        Assert.Equal(["evaluations-incomplete", "order-not-fixed"], reasons.Select(r => r.Code));
        Assert.Equal(table.BlindCodes.Order(StringComparer.Ordinal), reasons[0].BlindCodes.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ReportsAnOpenDiscrepancyThenReadyThenClosedInStepWithTheCloseCommand()
    {
        var table = await SeedTableAsync();
        using var judgeA = JudgeClient(table.JudgeSubs[0]);
        using var judgeB = JudgeClient(table.JudgeSubs[1]);
        await SubmitAsync(judgeA, table.TableId, table.EntryIds[0], Scores(1, 0, 2, 1, 1));
        await SubmitAsync(judgeB, table.TableId, table.EntryIds[0], Scores(10, 2, 15, 4, 8));
        await SubmitAsync(judgeA, table.TableId, table.EntryIds[1]);
        await SubmitAsync(judgeB, table.TableId, table.EntryIds[1]);

        var blocked = await ReadinessAsync(judgeA, table.TableId);
        Assert.False(blocked.CanClose);
        var reason = Assert.Single(blocked.Reasons);
        Assert.Equal("discrepancy-open", reason.Code);
        Assert.Equal([table.BlindCodes[0]], reason.BlindCodes);
        Assert.Equal(HttpStatusCode.Conflict, (await CloseAsync(judgeA, table.TableId)).StatusCode);

        Guid evaluationId;
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            evaluationId = await scope.ServiceProvider.GetTestDb().Evaluations
                .Where(e => e.TastingTableId == table.TableId && e.BeerEntryId == table.EntryIds[0] && e.Total == 5)
                .Select(e => e.Id).SingleAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(HttpStatusCode.OK, (await AdjustAsync(judgeA, table.TableId, evaluationId, ValidScores())).StatusCode);

        var ready = await ReadinessAsync(judgeA, table.TableId);
        Assert.True(ready.CanClose);
        Assert.Empty(ready.Reasons);
        Assert.Equal(HttpStatusCode.OK, (await CloseAsync(judgeA, table.TableId)).StatusCode);

        var closed = await ReadinessAsync(judgeA, table.TableId);
        Assert.False(closed.CanClose);
        Assert.Equal("table-closed", Assert.Single(closed.Reasons).Code);
    }

    [Fact]
    public async Task AJudgeWithoutASeatAtTheTableGets404()
    {
        var table = await SeedTableAsync();
        using var stranger = JudgeClient($"judge-{Guid.NewGuid():N}");

        using var response = await stranger.GetAsync(
            Urls.Rel($"/api/v1/me/tables/{table.TableId}/close-readiness"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ASubmissionTellsTheTableItsProgressChangedWithoutSayingWhoOrWhat()
    {
        var table = await SeedTableAsync();
        using var judgeB = JudgeClient(table.JudgeSubs[1]);
        await using var hub = await HubTestClient.ConnectAsync(
            Factory.Server, TestJwtIssuer.IssueToken(table.JudgeSubs[0], $"{table.JudgeSubs[0]}@brew.example", "JUDGE"));
        await hub.InvokeAsync("JoinTable", table.TableId);

        await SubmitAsync(judgeB, table.TableId, table.EntryIds[0]);

        var payload = await hub.NextAsync("TableProgressChanged", TimeSpan.FromSeconds(5));
        Assert.NotNull(payload);
        var property = Assert.Single(payload.Value.EnumerateObject());
        Assert.Equal("tableId", property.Name);
        Assert.Equal(table.TableId, property.Value.GetGuid());
    }
}
