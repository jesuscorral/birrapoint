using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;

namespace BirraPoint.Api.IntegrationTests.Realtime;

/// <summary>
/// Group-join authorization of <c>CompetitionHub</c> (contracts/signalr-hub.md): an organizer joins only the
/// competitions they own; a judge joins only a table where they are an active member, identified by account and never by
/// email (FR-328).
/// </summary>
public sealed class CompetitionHubJoinTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string NotAuthorizedOrganizer = "Not authorized to join this competition's organizer group.";
    private const string NotAuthorizedTable = "Not authorized to join this table.";

    private sealed record Setup(
        string OrganizerSub, Guid CompetitionId, Guid TableId, Guid SeatedId, string Seated, string OtherSeated, string Unseated);

    private HttpClient Client(string sub, string? email, string role)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestJwtIssuer.IssueToken(sub, email, role));
        return client;
    }

    /// <summary>A competition with two judges seated at one table and a third one accepted but not seated.</summary>
    private async Task<Setup> SeedAsync()
    {
        var organizerSub = $"organizer-{Guid.NewGuid():N}";
        using var organizer = Client(organizerSub, null, "ORGANIZER");
        var created = await organizer.PostAsJsonAsync("/api/v1/competitions", new
        {
            name = $"Hub {Guid.NewGuid():N}",
            venue = "Centro de Convenciones",
            startDate = "2026-08-01",
            endDate = "2026-08-03",
        }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var competitionId = (await created.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
            .GetProperty("id").GetGuid();

        string[] accounts = [.. Enumerable.Range(0, 3).Select(_ => $"judge-{Guid.NewGuid():N}")];
        var seeder = new ContractSeeder(factory.Services);
        var judgeIds = new List<Guid>();
        foreach (var account in accounts)
        {
            judgeIds.Add(await seeder.JudgeAsync(competitionId, Email(account), keycloakUserId: account));
        }

        var table = await organizer.PostAsJsonAsync(
            $"/api/v1/competitions/{competitionId}/tables",
            new { name = $"Table {Guid.NewGuid():N}", judgeIds = new[] { judgeIds[0], judgeIds[1] }, beerEntryIds = Array.Empty<Guid>() },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, table.StatusCode);
        var tableId = (await table.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
            .GetProperty("id").GetGuid();

        return new Setup(organizerSub, competitionId, tableId, judgeIds[0], accounts[0], accounts[1], accounts[2]);
    }

    private static string Email(string account) => $"{account}@brew.example";

    private async Task<string?> JoinTableAsync(string sub, string? email, Guid tableId)
    {
        await using var hub = await HubTestClient.ConnectAsync(factory.Server, TestJwtIssuer.IssueToken(sub, email, "JUDGE"));
        return await hub.InvokeForErrorAsync("JoinTable", tableId);
    }

    private async Task<string?> JoinCompetitionAsync(string sub, Guid competitionId)
    {
        await using var hub = await HubTestClient.ConnectAsync(factory.Server, TestJwtIssuer.IssueToken(sub, null, "ORGANIZER"));
        return await hub.InvokeForErrorAsync("JoinCompetitionAsOrganizer", competitionId);
    }

    [Fact]
    public async Task AnOrganizerJoinsTheOrganizerGroupOfACompetitionTheyOwn()
    {
        var setup = await SeedAsync();

        Assert.Null(await JoinCompetitionAsync(setup.OrganizerSub, setup.CompetitionId));
    }

    [Fact]
    public async Task AnOrganizerIsRejectedOnACompetitionOwnedBySomeoneElse()
    {
        var setup = await SeedAsync();

        var error = await JoinCompetitionAsync($"organizer-{Guid.NewGuid():N}", setup.CompetitionId);

        Assert.NotNull(error);
        Assert.Contains(NotAuthorizedOrganizer, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnOrganizerIsRejectedOnAnUnknownCompetition()
    {
        var setup = await SeedAsync();

        var error = await JoinCompetitionAsync(setup.OrganizerSub, Guid.NewGuid());

        Assert.NotNull(error);
        Assert.Contains(NotAuthorizedOrganizer, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AJudgeSeatedAtTheTableJoinsWhateverTheirEmail()
    {
        var setup = await SeedAsync();

        Assert.Null(await JoinTableAsync(setup.Seated, email: null, setup.TableId));
    }

    [Fact]
    public async Task AnotherAccountWithTheVerifiedEmailOfASeatedJudgeIsRejected()
    {
        var setup = await SeedAsync();

        var error = await JoinTableAsync($"judge-{Guid.NewGuid():N}", Email(setup.Seated), setup.TableId);

        Assert.NotNull(error);
        Assert.Contains(NotAuthorizedTable, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAcceptedJudgeWhoIsNotSeatedAtTheTableIsRejected()
    {
        var setup = await SeedAsync();

        var error = await JoinTableAsync(setup.Unseated, Email(setup.Unseated), setup.TableId);

        Assert.NotNull(error);
        Assert.Contains(NotAuthorizedTable, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStrangerWithNoJudgeRowIsRejected()
    {
        var setup = await SeedAsync();

        var error = await JoinTableAsync($"judge-{Guid.NewGuid():N}", $"stranger-{Guid.NewGuid():N}@brew.example", setup.TableId);

        Assert.NotNull(error);
        Assert.Contains(NotAuthorizedTable, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AJudgeRemovedFromTheTableIsRejected()
    {
        var setup = await SeedAsync();
        Assert.Null(await JoinTableAsync(setup.OtherSeated, Email(setup.OtherSeated), setup.TableId));

        using var organizer = Client(setup.OrganizerSub, null, "ORGANIZER");
        var update = await organizer.PutAsJsonAsync(
            $"/api/v1/competitions/{setup.CompetitionId}/tables/{setup.TableId}",
            new
            {
                name = $"Table {Guid.NewGuid():N}",
                judgeIds = new[] { setup.SeatedId },
                beerEntryIds = Array.Empty<Guid>(),
            }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var error = await JoinTableAsync(setup.OtherSeated, Email(setup.OtherSeated), setup.TableId);

        Assert.NotNull(error);
        Assert.Contains(NotAuthorizedTable, error, StringComparison.Ordinal);
        Assert.Null(await JoinTableAsync(setup.Seated, Email(setup.Seated), setup.TableId));
    }

    [Fact]
    public async Task JoiningAnUnknownTableIsRejected()
    {
        var setup = await SeedAsync();

        var error = await JoinTableAsync(setup.Seated, Email(setup.Seated), Guid.NewGuid());

        Assert.NotNull(error);
        Assert.Contains(NotAuthorizedTable, error, StringComparison.Ordinal);
    }
}
