using System.Net;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.TestHost;

namespace BirraPoint.Api.IntegrationTests.Modules.Judging.Monitoring.Features.GetJudgeEvaluations;

/// <summary>GET /competitions/{id}/tables/{tableId}/judges/{judgeId}/evaluations (US91, FR-385, FR-388 to FR-390).</summary>
public sealed class GetJudgeEvaluationsApiTests(ApiFactory factory) : MonitoringApiTestBase(factory), IClassFixture<ApiFactory>
{
    private static Task<HttpResponseMessage> GetAsync(HttpClient client, Guid competitionId, Guid tableId, Guid judgeId) =>
        client.GetAsync(Urls.Rel($"/api/v1/competitions/{competitionId}/tables/{tableId}/judges/{judgeId}/evaluations"));

    [Fact]
    public async Task AJudgeShowsTheirSheetForEachBeerAndWhatIsPending()
    {
        using var organizer = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var seeded = await SeedProgressTableAsync(
            organizer, """{"aroma":{"malt":2,"maltInappropriate":true},"offFlavors":["Smoky"]}""", "Muy bien hecha.");

        using var response = await GetAsync(organizer, seeded.CompetitionId, seeded.TableId, seeded.Ana);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        AssertNoEntrant(json);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal("Mesa 1", root.GetProperty("tableName").GetString());
        Assert.Equal("Open", root.GetProperty("tableState").GetString());
        Assert.Equal(seeded.Ana, root.GetProperty("judge").GetProperty("judgeId").GetGuid());
        Assert.StartsWith("ana-", root.GetProperty("judge").GetProperty("displayName").GetString(), StringComparison.Ordinal);
        Assert.False(root.GetProperty("judge").GetProperty("removed").GetBoolean());

        var samples = root.GetProperty("samples").EnumerateArray().ToList();
        Assert.Equal([seeded.FirstBeer, seeded.SecondBeer], samples.Select(s => s.GetProperty("beerEntryId").GetGuid()));
        Assert.Equal(JsonValueKind.Null, samples[1].GetProperty("evaluation").ValueKind);
        var sheet = samples[0].GetProperty("evaluation");
        Assert.Equal(10, sheet.GetProperty("scores").GetProperty("aroma").GetInt32());
        Assert.Equal(LongComment, sheet.GetProperty("comments").GetProperty("overall").GetString());
        Assert.Equal(39, sheet.GetProperty("total").GetInt32());
        Assert.Equal("PendingConsensus", sheet.GetProperty("status").GetString());
        Assert.Equal(2, sheet.GetProperty("descriptors").GetProperty("aroma").GetProperty("malt").GetInt32());
        Assert.Equal("Muy bien hecha.", sheet.GetProperty("feedback").GetString());
        Assert.True(sheet.GetProperty("submittedAt").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddHours(-1));
    }

    [Fact]
    public async Task ARemovedJudgeCanStillBeRead()
    {
        using var organizer = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var seeded = await SeedProgressTableAsync(organizer);

        using var response = await GetAsync(organizer, seeded.CompetitionId, seeded.TableId, seeded.Carla);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.True(document.RootElement.GetProperty("judge").GetProperty("removed").GetBoolean());
        Assert.Equal(39, document.RootElement.GetProperty("samples")[0].GetProperty("evaluation").GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task OnlyTheOrganizerOfTheCompetitionReachesAJudgeWhoSatAtTheTable()
    {
        using var organizer = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var seeded = await SeedProgressTableAsync(organizer);
        var sub = $"judge-{Guid.NewGuid():N}";
        var elsewhere = await SeedJudgeAsync(seeded.CompetitionId, $"{sub}@brew.example", sub);
        using var stranger = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        using var judge = JudgeClient(sub);
        using var anonymous = Factory.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(organizer, seeded.CompetitionId, seeded.TableId, elsewhere)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(stranger, seeded.CompetitionId, seeded.TableId, seeded.Ana)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(judge, seeded.CompetitionId, seeded.TableId, seeded.Ana)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(anonymous, seeded.CompetitionId, seeded.TableId, seeded.Ana)).StatusCode);
    }
}
