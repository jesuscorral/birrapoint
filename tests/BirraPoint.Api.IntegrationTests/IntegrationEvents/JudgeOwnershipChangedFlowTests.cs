using BirraPoint.Api.IntegrationTests.TestHost;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

/// <summary>
/// A brewer registration that links or re-addresses a participant changes who owns
/// which beers (US59, FR-226, FR-248). The Best of Show flags follow, the organizers get <c>JudgeConflictDetected</c>
/// when the judge sits with one of them (FR-082, FR-084), and the judge stays seated.
/// </summary>
public sealed class JudgeOwnershipChangedFlowTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private static readonly TimeSpan NoAlertWindow = TimeSpan.FromSeconds(1.5);

    private readonly ApiFactory _factory = factory;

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
    public async Task ARegistrationThatTakesOverABeerOfAnotherTableFlagsItButSendsNoAlert()
    {
        var organizerSub = NewOrganizerSub();
        using var organizer = OrganizerClient(_factory, organizerSub);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        var seat = await SeedSeatedJudgeAsync(
            _factory.Services, competition.Id, NewEmail("judge-old"), NewEmail("someone-else"), account.Sub);
        var participantId = await SeedParticipantAsync(_factory.Services, competition.Id, "Elsewhere Brewer", account.Email);
        var elsewhere = await SeedEntryAsync(_factory.Services, competition.Id, participantId, "Elsewhere Brew");
        await using var hub = await OrganizerHubAsync(_factory, organizerSub, competition.Id);
        using var brewer = ClientFor(_factory, account);

        await RegisterOkAsync(brewer, competition.Slug, [Beer(competition)]);

        Assert.True(await IsNotValidForBosAsync(_factory.Services, elsewhere));
        Assert.False(await IsNotValidForBosAsync(_factory.Services, seat.EntryId));
        Assert.Null(await hub.NextAsync("JudgeConflictDetected", NoAlertWindow));
    }
}
