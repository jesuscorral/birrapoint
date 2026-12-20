using System.Net;
using BirraPoint.Api.IntegrationTests.Modules.Publication.Dispatch;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Contracts.Organization.IntegrationEvents;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

/// <summary>
/// Finalizing travels as the <c>organization.competition-finalized</c> message through the shared MassTransit outbox
/// (FR-124, FR-125, SC-040): it is stored only with the committed state change, nothing happens in Publication until
/// it is delivered, a restart between commit and delivery loses nothing and a repeated <c>MessageId</c> has one effect.
/// </summary>
public sealed class CompetitionFinalizedFlowTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private const string Entity = "organization.competition-finalized";
    private static readonly TimeSpan Reaction = TimeSpan.FromSeconds(15);

    /// <summary>1 once Publication reacted to the message: the competition's results pipeline row exists (FR-136).</summary>
    private Task<long> PipelinesAsync(Guid competitionId) => DispatchDb.PipelineCountAsync(ConnectionString, competitionId);

    [Fact]
    public async Task CommitStoresOneMessageAndTheReactionRunsOnceAfterARestartBetweenCommitAndDelivery()
    {
        Guid competitionId;
        Guid messageId;

        // Delivery held: the application stops between commit and delivery.
        await using (var held = NewMessagingHost(holdOutbox: true))
        {
            using var organizer = OrganizerClient(held.Factory, NewOrganizerSub());
            var closed = await SeedClosedCompetitionAsync(held.Factory, organizer, "Finalized");
            competitionId = closed.CompetitionId;

            Assert.Equal(HttpStatusCode.OK, (await TransitionAsync(organizer, competitionId, "Finalized")).StatusCode);

            Assert.Equal(1, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, competitionId));
            messageId = await MassTransitDb.OutboxMessageIdAsync(ConnectionString, Entity, competitionId);
            Assert.Equal(0, await PipelinesAsync(competitionId));
            Assert.Equal(0, await MassTransitDb.ConsumedCountAsync(ConnectionString, messageId));
        }

        // The application restarts: the committed message is delivered.
        await using var running = NewMessagingHost();
        _ = running.Services;

        await EventualAssert.EqualAsync(1L, () => PipelinesAsync(competitionId), "one results pipeline started by Publication", Reaction);
        await EventualAssert.EqualAsync(
            1L, () => MassTransitDb.ConsumedCountAsync(ConnectionString, messageId), "message consumed by exactly one endpoint", Reaction);
        await EventualAssert.EqualAsync(
            0L, () => MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, competitionId), "outbox row delivered and removed", Reaction);
    }

    [Fact]
    public async Task AFinalizeThatDoesNotCommitLeavesNoMessageAndALaterOneStoresExactlyOne()
    {
        await using var held = NewMessagingHost(holdOutbox: true);
        using var organizer = OrganizerClient(held.Factory, NewOrganizerSub());
        var closed = await SeedClosedCompetitionAsync(held.Factory, organizer, "FinalizeRollback");

        held.Failure.Arm();
        var failed = await TransitionAsync(organizer, closed.CompetitionId, "Finalized");
        held.Failure.Disarm();

        Assert.False(failed.IsSuccessStatusCode);
        Assert.Equal(0, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, closed.CompetitionId));
        Assert.Equal(0, await PipelinesAsync(closed.CompetitionId));

        Assert.Equal(HttpStatusCode.OK, (await TransitionAsync(organizer, closed.CompetitionId, "Finalized")).StatusCode);
        Assert.Equal(1, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, closed.CompetitionId));
    }

    [Fact]
    public async Task ARolledBackFinalizeDeliversNothingWhileAnotherCompetitionStillDelivers()
    {
        await using var host = NewMessagingHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var rolledBack = await SeedClosedCompetitionAsync(host.Factory, organizer, "FinalizeNoDelivery");
        var delivered = await SeedClosedCompetitionAsync(host.Factory, organizer, "FinalizeDelivered");

        host.Failure.Arm();
        Assert.False((await TransitionAsync(organizer, rolledBack.CompetitionId, "Finalized")).IsSuccessStatusCode);
        host.Failure.Disarm();
        Assert.Equal(HttpStatusCode.OK, (await TransitionAsync(organizer, delivered.CompetitionId, "Finalized")).StatusCode);

        await EventualAssert.EqualAsync(1L, () => PipelinesAsync(delivered.CompetitionId), "the committed finalize reacted", Reaction);
        Assert.Equal(0, await PipelinesAsync(rolledBack.CompetitionId));
        Assert.Equal(0, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, rolledBack.CompetitionId));
    }

    [Fact]
    public async Task TheSameMessageIdDeliveredThreeTimesHasOneEffect()
    {
        await using var host = NewMessagingHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(organizer, "FinalizedRedelivery");
        var messageId = Guid.NewGuid();

        for (var delivery = 0; delivery < 3; delivery++)
        {
            await PublishWithIdAsync(host.Services, new CompetitionFinalized(competitionId), messageId);
        }

        await EventualAssert.EqualAsync(1L, () => PipelinesAsync(competitionId), "one results pipeline", Reaction);
        await AwaitConsumedAsync(messageId);
        await EventualAssert.EqualAsync(
            1L, () => MassTransitDb.ConsumedCountAsync(ConnectionString, messageId), "one consumer inbox row for the message id", Reaction);
        Assert.Equal(1, await PipelinesAsync(competitionId));
    }

    [Fact]
    public async Task ConcurrentFinalizeRequestsStoreExactlyOneMessage()
    {
        await using var host = NewMessagingHost(holdOutbox: true);
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var closed = await SeedClosedCompetitionAsync(host.Factory, organizer, "FinalizeRace");

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ => TransitionAsync(organizer, closed.CompetitionId, "Finalized")));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(1, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, closed.CompetitionId));
    }

    [Fact]
    public async Task NoOtherTransitionStoresAMessage()
    {
        await using var host = NewMessagingHost(holdOutbox: true);
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(organizer);

        Assert.Equal(HttpStatusCode.OK, (await TransitionAsync(organizer, competitionId, "Active")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await TransitionAsync(organizer, competitionId, "InEvaluation")).StatusCode);

        Assert.Equal(0, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, competitionId));
    }
}
