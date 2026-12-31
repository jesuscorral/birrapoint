using System.Net;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.TestHost;

namespace BirraPoint.Api.IntegrationTests.Modules.Judging.Monitoring.Features.GetTableProgress;

/// <summary>GET /competitions/{id}/tables/{tableId}/progress (US90, FR-384, FR-388 to FR-390).</summary>
public sealed class GetTableProgressApiTests(ApiFactory factory) : MonitoringApiTestBase(factory), IClassFixture<ApiFactory>
{
    private static Task<HttpResponseMessage> GetAsync(HttpClient client, Guid competitionId, Guid tableId) =>
        client.GetAsync(Urls.Rel($"/api/v1/competitions/{competitionId}/tables/{tableId}/progress"));

    [Fact]
    public async Task ATableShowsWhoSentWhatAndItsOpenDiscrepancies()
    {
        using var organizer = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var seeded = await SeedProgressTableAsync(organizer);

        using var response = await GetAsync(organizer, seeded.CompetitionId, seeded.TableId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        AssertNoEntrant(json);
        using var document = JsonDocument.Parse(json);
        var table = document.RootElement;
        Assert.Equal("Mesa 1", table.GetProperty("name").GetString());
        Assert.Equal("Open", table.GetProperty("state").GetString());
        Assert.False(table.GetProperty("orderFixed").GetBoolean());
        Assert.Equal(
            (2, 4, 50),
            (table.GetProperty("completed").GetInt32(), table.GetProperty("expected").GetInt32(), table.GetProperty("percent").GetInt32()));

        // The removed judge goes last, and keeps what they sent (FR-388).
        Assert.Equal(
            [(seeded.Ana, false, 1), (seeded.Berta, false, 1), (seeded.Carla, true, 1)],
            table.GetProperty("judges").EnumerateArray().Select(j => (
                j.GetProperty("judgeId").GetGuid(), j.GetProperty("removed").GetBoolean(), j.GetProperty("completed").GetInt32())));
        Assert.Equal(
            [seeded.FirstBeer, seeded.SecondBeer],
            table.GetProperty("samples").EnumerateArray().Select(s => s.GetProperty("beerEntryId").GetGuid()));

        var evaluations = table.GetProperty("evaluations").EnumerateArray().ToDictionary(
            e => e.GetProperty("judgeId").GetGuid(),
            e => (e.GetProperty("beerEntryId").GetGuid(), e.GetProperty("status").GetString(), e.GetProperty("total").GetInt32()));
        Assert.Equal(3, evaluations.Count);
        Assert.Equal((seeded.FirstBeer, "PendingConsensus", 39), evaluations[seeded.Ana]);
        Assert.Equal((seeded.FirstBeer, "PendingConsensus", 24), evaluations[seeded.Berta]);
        Assert.Equal((seeded.FirstBeer, "Confirmed", 39), evaluations[seeded.Carla]);

        var discrepancy = Assert.Single(table.GetProperty("discrepancies").EnumerateArray());
        Assert.Equal(seeded.FirstBeer, discrepancy.GetProperty("beerEntryId").GetGuid());
        Assert.Equal(
            [(seeded.Ana, 39), (seeded.Berta, 24)],
            discrepancy.GetProperty("judges").EnumerateArray().Select(j => (j.GetProperty("judgeId").GetGuid(), j.GetProperty("total").GetInt32())));
    }

    [Fact]
    public async Task ATableWithoutJudgesOrBeersHasNothingExpected()
    {
        using var organizer = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var competitionId = await CreateCompetitionAsync(organizer);
        var tableId = await SeedTableAsync(competitionId, "Mesa vacía");

        using var response = await GetAsync(organizer, competitionId, tableId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, document.RootElement.GetProperty("expected").GetInt32());
        Assert.Empty(document.RootElement.GetProperty("judges").EnumerateArray());
        Assert.Empty(document.RootElement.GetProperty("samples").EnumerateArray());
    }

    [Fact]
    public async Task OnlyTheOrganizerOfTheCompetitionReachesATable()
    {
        using var organizer = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var seeded = await SeedProgressTableAsync(organizer);
        var otherCompetition = await CreateCompetitionAsync(organizer);
        using var stranger = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        using var judge = JudgeClient($"judge-{Guid.NewGuid():N}");
        using var anonymous = Factory.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(stranger, seeded.CompetitionId, seeded.TableId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(organizer, otherCompetition, seeded.TableId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(judge, seeded.CompetitionId, seeded.TableId)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(anonymous, seeded.CompetitionId, seeded.TableId)).StatusCode);
    }
}
