using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Contracts.Organization.IntegrationEvents;
using Microsoft.AspNetCore.Mvc.Testing;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

/// <summary>
/// How <c>organization.judge-ownership-changed</c> is stored and delivered (FR-084, ADR-0045): once, only with the change
/// that causes it, and also across a restart. Every test starts its own host; the class factory's one must stay stopped, or
/// it would consume the messages.
/// </summary>
public sealed class JudgeOwnershipChangedDeliveryTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private const string Entity = "organization.judge-ownership-changed";
    private static readonly TimeSpan AlertTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan NoAlertWindow = TimeSpan.FromSeconds(1.5);

    [Fact]
    public async Task TheSameMessageIdDeliveredThreeTimesSendsOneAlert()
    {
        await using var host = NewMessagingHost();
        var organizerSub = NewOrganizerSub();
        using var organizer = OrganizerClient(host.Factory, organizerSub);
        var competitionId = await CreateCompetitionAsync(organizer);
        var email = NewEmail("judge");
        var seat = await SeedSeatedJudgeAsync(host.Services, competitionId, email, email, $"judge-{Guid.NewGuid():N}");
        await using var hub = await OrganizerHubAsync(host.Factory, organizerSub, competitionId);
        var messageId = Guid.NewGuid();

        for (var delivery = 0; delivery < 3; delivery++)
        {
            await PublishWithIdAsync(host.Services, new JudgeOwnershipChanged(competitionId, seat.JudgeId), messageId);
        }

        await AssertAlertAsync(hub, seat);
        await AwaitConsumedAsync(messageId);
        Assert.Null(await hub.NextAsync("JudgeConflictDetected", NoAlertWindow));
    }

    [Fact]
    public async Task ARegistrationStoresOneMessageAndOneThatDoesNotCommitNoneAndARestartStillDeliversIt()
    {
        Guid messageId;
        Guid competitionId;
        await using (var held = NewMessagingHost(holdOutbox: true))
        {
            using var organizer = OrganizerClient(held.Factory, NewOrganizerSub());
            var competition = await PublishAsync(organizer);
            competitionId = competition.Id;
            var account = NewAccount();
            await SeedSeatedJudgeAsync(held.Services, competitionId, NewEmail("judge-old"), account.Email, account.Sub);
            using var brewer = ClientFor(held.Factory, account);

            held.Failure.Arm();
            using (var failed = await RegisterAsync(brewer, competition.Slug, [Beer(competition)]))
            {
                Assert.False(failed.IsSuccessStatusCode);
            }

            held.Failure.Disarm();
            Assert.Equal(0, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, competitionId));

            await RegisterOkAsync(brewer, competition.Slug, [Beer(competition)]);
            Assert.Equal(1, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, competitionId));
            messageId = await MassTransitDb.OutboxMessageIdAsync(ConnectionString, Entity, competitionId);
        }

        await using var running = NewMessagingHost();
        _ = running.Services;

        await EventualAssert.EqualAsync(
            2L, () => MassTransitDb.ConsumedCountAsync(ConnectionString, messageId), "message consumed by Organization and Judging", AlertTimeout);
        await EventualAssert.EqualAsync(
            0L, () => MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, competitionId), "outbox row delivered and removed", AlertTimeout);
    }
}
