using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.Modules.Organization.Entries;
using BirraPoint.Api.IntegrationTests.TestHost;

namespace BirraPoint.Api.IntegrationTests.Persistence;

/// <summary>
/// With no foreign key between modules (FR-093) an id that points into another module is validated through that
/// module's contracts, not by the database: unknown or foreign ids keep today's responses and persist nothing
/// (R-107-6).
/// </summary>
public sealed class CrossModuleReferenceTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

    private Task<Guid> SeedJudgeAsync(Guid competitionId) =>
        new ContractSeeder(factory.Services).JudgeAsync(competitionId, $"ref-{Guid.NewGuid():N}@brew.example");

    private Task<Guid> SeedBeerAsync(Guid competitionId) =>
        new ContractSeeder(factory.Services).EntryAsync(competitionId, $"brewer-{Guid.NewGuid():N}@brew.example");

    private static Task<HttpResponseMessage> PostTableAsync(
        HttpClient organizer, Guid competitionId, IEnumerable<Guid> judgeIds, IEnumerable<Guid> beerEntryIds) =>
        organizer.PostAsJsonAsync(
            $"/api/v1/competitions/{competitionId}/tables",
            new { name = $"Table {Guid.NewGuid():N}", judgeIds, beerEntryIds }, TestContext.Current.CancellationToken);

    private static async Task AssertNoTablesAsync(HttpClient organizer, Guid competitionId)
    {
        var listed = await organizer.GetAsync(
            Urls.Rel($"/api/v1/competitions/{competitionId}/tables"), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        Assert.Empty((await ReadAsync(listed)).EnumerateArray());
    }

    [Fact]
    public async Task CreatingATableWithAnUnknownJudgeIdReturns400AndPersistsNothing()
    {
        using var organizer = EntriesApi.OrganizerClient(factory);
        var competitionId = (await EntriesApi.PublishAsync(organizer)).Id;

        var response = await PostTableAsync(organizer, competitionId, [Guid.NewGuid()], []);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertNoTablesAsync(organizer, competitionId);
    }

    [Fact]
    public async Task CreatingATableWithAJudgeOfAnotherCompetitionReturns400AndPersistsNothing()
    {
        using var organizer = EntriesApi.OrganizerClient(factory);
        var competitionId = (await EntriesApi.PublishAsync(organizer)).Id;
        var otherCompetitionId = (await EntriesApi.PublishAsync(organizer)).Id;
        var foreignJudgeId = await SeedJudgeAsync(otherCompetitionId);

        var response = await PostTableAsync(organizer, competitionId, [foreignJudgeId], []);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertNoTablesAsync(organizer, competitionId);
    }

    [Fact]
    public async Task CreatingATableWithAnUnknownEntryIdReturns400AndPersistsNothing()
    {
        using var organizer = EntriesApi.OrganizerClient(factory);
        var competitionId = (await EntriesApi.PublishAsync(organizer)).Id;

        var response = await PostTableAsync(organizer, competitionId, [], [Guid.NewGuid()]);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertNoTablesAsync(organizer, competitionId);
    }

    [Fact]
    public async Task CreatingATableWithAnEntryOfAnotherCompetitionReturns400AndPersistsNothing()
    {
        using var organizer = EntriesApi.OrganizerClient(factory);
        var competitionId = (await EntriesApi.PublishAsync(organizer)).Id;
        var otherCompetitionId = (await EntriesApi.PublishAsync(organizer)).Id;
        var foreignEntryId = await SeedBeerAsync(otherCompetitionId);

        var response = await PostTableAsync(organizer, competitionId, [], [foreignEntryId]);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertNoTablesAsync(organizer, competitionId);
    }

    [Fact]
    public async Task UpdatingATableWithUnknownOrForeignJudgeAndEntryIdsReturns400AndKeepsTheTable()
    {
        using var organizer = EntriesApi.OrganizerClient(factory);
        var competitionId = (await EntriesApi.PublishAsync(organizer)).Id;
        var otherCompetitionId = (await EntriesApi.PublishAsync(organizer)).Id;
        var foreignJudgeId = await SeedJudgeAsync(otherCompetitionId);
        var foreignEntryId = await SeedBeerAsync(otherCompetitionId);
        var created = await PostTableAsync(organizer, competitionId, [], []);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var table = await ReadAsync(created);
        var tableId = table.GetProperty("id").GetGuid();
        var name = table.GetProperty("name").GetString();

        foreach (var (judgeIds, entryIds) in new (Guid[], Guid[])[]
        {
            ([Guid.NewGuid()], []),
            ([foreignJudgeId], []),
            ([], [Guid.NewGuid()]),
            ([], [foreignEntryId]),
        })
        {
            var response = await organizer.PutAsJsonAsync(
                $"/api/v1/competitions/{competitionId}/tables/{tableId}",
                new { name, judgeIds, beerEntryIds = entryIds }, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var listed = await organizer.GetAsync(
            Urls.Rel($"/api/v1/competitions/{competitionId}/tables"), TestContext.Current.CancellationToken);
        var tables = (await ReadAsync(listed)).EnumerateArray().ToList();
        Assert.Equal(tableId, Assert.Single(tables).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task JoiningAnUnknownTableOnTheHubIsRejected()
    {
        await using var hub = await HubTestClient.ConnectAsync(
            factory.Server, TestJwtIssuer.IssueToken($"judge-{Guid.NewGuid():N}", $"nobody-{Guid.NewGuid():N}@brew.example", "JUDGE"));

        var error = await hub.InvokeForErrorAsync("JoinTable", Guid.NewGuid());

        Assert.NotNull(error);
        Assert.Contains("Not authorized to join this table.", error, StringComparison.Ordinal);
    }
}
