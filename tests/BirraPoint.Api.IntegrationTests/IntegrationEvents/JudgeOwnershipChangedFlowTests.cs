using System.Net;
using System.Net.Http.Headers;
using BirraPoint.Api.IntegrationTests.TestHost;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;
using Applications = BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications.JudgeApplicationsApi;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

/// <summary>
/// Linking a judge to an account, or a brewer registration that links or re-addresses a participant, changes who owns
/// which beers (US59, FR-226, FR-248). The Best of Show flags follow, the organizers get <c>JudgeConflictDetected</c>
/// when the judge sits with one of them (FR-082, FR-084), and the judge stays seated.
/// </summary>
public sealed class JudgeOwnershipChangedFlowTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private const string Entity = "organization.judge-ownership-changed";
    private static readonly TimeSpan AlertTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan NoAlertWindow = TimeSpan.FromSeconds(1.5);

    private readonly ApiFactory _factory = factory;

    private sealed record Seat(Guid TableId, Guid JudgeId, Guid EntryId);

    /// <summary>The judge sits at a table whose only sample is the only beer of the participant at <paramref name="ownerEmail"/>.</summary>
    private static async Task<Seat> SeedSeatedJudgeAsync(
        IServiceProvider services, Guid competitionId, string judgeEmail, string ownerEmail, string? judgeAccount = null)
    {
        var judgeId = await SeedJudgeAsync(services, competitionId, judgeEmail, judgeAccount);
        var participantId = await SeedParticipantAsync(services, competitionId, "Secret Brewer", ownerEmail);
        var entryId = await SeedEntryAsync(services, competitionId, participantId, "Secret Brew");
        var tableId = await SeedTableAsync(services, competitionId, "Table A");
        await SeedTableSeatAsync(services, tableId, judgeId);
        await SeedTableSampleAsync(services, tableId, entryId);
        return new Seat(tableId, judgeId, entryId);
    }

    private Task SetParticipantAccountAsync(Guid competitionId, string email, string account) =>
        MessagingDb.ExecuteAsync(
            ConnectionString,
            "UPDATE organization.\"Participants\" SET \"KeycloakUserId\" = @account WHERE \"CompetitionId\" = @id AND \"Email\" = @email",
            ("account", account), ("id", competitionId), ("email", email));

    private static async Task<HubTestClient> OrganizerHubAsync(ApiFactory factory, string organizerSub, Guid competitionId)
    {
        var hub = await HubTestClient.ConnectAsync(factory.Server, TestJwtIssuer.IssueToken(organizerSub, null, "ORGANIZER"));
        await hub.InvokeAsync("JoinCompetitionAsOrganizer", competitionId);
        return hub;
    }

    private static async Task AssertAlertAsync(HubTestClient hub, Seat seat)
    {
        var alert = await hub.NextAsync("JudgeConflictDetected", AlertTimeout);
        Assert.NotNull(alert);
        Assert.Equal(seat.TableId, alert.Value.GetProperty("tableId").GetGuid());
        Assert.Equal(seat.JudgeId, alert.Value.GetProperty("judgeId").GetGuid());
        Assert.Equal([seat.EntryId], alert.Value.GetProperty("beerEntryIds").EnumerateArray().Select(e => e.GetGuid()));
    }

    private static HttpClient SignedInJudge(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host, string sub, string email)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestJwtIssuer.IssueToken(sub, email, "JUDGE"));
        return client;
    }

    private static async Task VisitAsync(HttpClient judge)
    {
        using var response = await judge.GetAsync(Urls.Rel("/api/v1/me/tables"), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ARegistrationThatTakesOverImportedBeersFlagsThemAndAlertsWhenTheirJudgeIsSeated()
    {
        var organizerSub = NewOrganizerSub();
        using var organizer = OrganizerClient(_factory, organizerSub);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        var seat = await SeedSeatedJudgeAsync(
            _factory.Services, competition.Id, NewEmail("judge-old"), account.Email, account.Sub);
        await using var hub = await OrganizerHubAsync(_factory, organizerSub, competition.Id);
        using var brewer = ClientFor(_factory, account);

        await RegisterOkAsync(brewer, competition.Slug, [Beer(competition)]);

        Assert.True(await IsNotValidForBosAsync(_factory.Services, seat.EntryId));
        await AssertAlertAsync(hub, seat);
        Assert.True(await IsSeatedAsync(_factory.Services, seat.TableId, seat.JudgeId));
    }

    [Fact]
    public async Task TheFirstVisitOfAnAddedJudgeRecomputesTheFlagsAndAlertsWhenSeatedWithAnOwnBeer()
    {
        var organizerSub = NewOrganizerSub();
        using var organizer = OrganizerClient(_factory, organizerSub);
        var competition = await PublishAsync(organizer);
        var sub = $"judge-{Guid.NewGuid():N}";
        var email = NewEmail("judge-new");
        var ownerEmail = NewEmail("brewer-old");
        var seat = await SeedSeatedJudgeAsync(_factory.Services, competition.Id, email, ownerEmail);
        await SetParticipantAccountAsync(competition.Id, ownerEmail, sub);
        // Another account's beer under the judge's address: theirs only while the judge has no account.
        var otherParticipant = await SeedParticipantAsync(_factory.Services, competition.Id, "Other Brewer", email);
        var otherEntry = await SeedEntryAsync(_factory.Services, competition.Id, otherParticipant, "Other Brew");
        await SetParticipantAccountAsync(competition.Id, email, $"other-{Guid.NewGuid():N}");
        await MessagingDb.ExecuteAsync(
            ConnectionString, "UPDATE organization.\"BeerEntries\" SET \"NotValidForBos\" = true WHERE \"Id\" = @id", ("id", otherEntry));
        await using var hub = await OrganizerHubAsync(_factory, organizerSub, competition.Id);
        using var judge = SignedInJudge(_factory, sub, email);

        await VisitAsync(judge);

        await AssertAlertAsync(hub, seat);
        await EventualAssert.TrueAsync(
            async () => await IsNotValidForBosAsync(_factory.Services, seat.EntryId)
                && !await IsNotValidForBosAsync(_factory.Services, otherEntry),
            "Best of Show flags recomputed after the link");
        Assert.True(await IsSeatedAsync(_factory.Services, seat.TableId, seat.JudgeId));

        await VisitAsync(judge);
        Assert.Null(await hub.NextAsync("JudgeConflictDetected", NoAlertWindow));
    }

    [Fact]
    public async Task OnlyTheVisitThatLinksStoresAMessageAndOneThatDoesNotCommitStoresNone()
    {
        await using var held = NewMessagingHost(holdOutbox: true);
        using var organizer = OrganizerClient(held.Factory, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(organizer);
        var sub = $"judge-{Guid.NewGuid():N}";
        var email = NewEmail("judge");
        await SeedJudgeAsync(held.Services, competitionId, email);
        using var judge = SignedInJudge(held.Factory, sub, email);

        held.Failure.Arm();
        using (var failed = await judge.GetAsync(Urls.Rel("/api/v1/me/tables"), TestContext.Current.CancellationToken))
        {
            Assert.False(failed.IsSuccessStatusCode);
        }

        held.Failure.Disarm();
        Assert.Equal(0, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, competitionId));

        await VisitAsync(judge);
        await VisitAsync(judge);

        Assert.Equal(1, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, competitionId));
    }

    [Fact]
    public async Task TheApplicationOfAnAddedJudgeFlagsTheirBeerAtOnceAndAlertsWhenSeatedWithIt()
    {
        var organizerSub = NewOrganizerSub();
        using var organizer = OrganizerClient(_factory, organizerSub);
        var competition = await Applications.PublishAsync(organizer);
        var account = Applications.NewAccount();
        var ownerEmail = NewEmail("brewer-old");
        var seat = await SeedSeatedJudgeAsync(_factory.Services, competition.Id, account.Email, ownerEmail);
        await SetParticipantAccountAsync(competition.Id, ownerEmail, account.Sub);
        await using var hub = await OrganizerHubAsync(_factory, organizerSub, competition.Id);
        using var applicant = Applications.ClientFor(_factory, account);

        await Applications.ApplyOkAsync(applicant, competition.Slug);

        Assert.True(await IsNotValidForBosAsync(_factory.Services, seat.EntryId));
        await AssertAlertAsync(hub, seat);
        Assert.True(await IsSeatedAsync(_factory.Services, seat.TableId, seat.JudgeId));
    }
}
