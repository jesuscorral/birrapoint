using System.Net;
using BirraPoint.Api.IntegrationTests.Modules.Publication.Dispatch;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Contracts.Judging.IntegrationEvents;
using BirraPoint.Contracts.Organization;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

/// <summary>
/// Correcting an evaluation of a finalized competition travels as the <c>judging.evaluation-corrected</c> message through the
/// shared outbox (FR-083, FR-139, US21): it is stored only with the committed correction, a restart between commit and delivery
/// loses nothing, and a repeated <c>MessageId</c> has one effect on the results pipeline. What Publication then does with it
/// (sheet and ZIP refresh, pending list, no email) is covered by <c>RefreshAfterCorrectionTests</c>. Before finalizing nothing is
/// published.
/// </summary>
public sealed class EvaluationCorrectedFlowTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private const string Entity = "judging.evaluation-corrected";

    /// <summary>A finalized competition whose pipeline has generated the sheets but not the archive, so a refresh is recorded in the
    /// pending list and is observable there.</summary>
    private async Task SeedUnfinishedPipelineAsync(Guid competitionId) =>
        await DispatchDb.SeedPipelineAsync(ConnectionString, competitionId, "Completed", "Pending");

    private async Task<IReadOnlyList<Guid>> PendingAsync(Guid competitionId) =>
        (await DispatchDb.PipelineAsync(ConnectionString, competitionId))?.PendingRefreshEntryIds ?? [];

    [Fact]
    public async Task CorrectingBeforeFinalizingStoresNoMessageAndRecordsNoRefresh()
    {
        await using var messaging = NewMessagingHost(holdOutbox: true);
        var host = messaging.Factory;
        using var organizer = OrganizerClient(host, NewOrganizerSub());
        var closed = await SeedClosedCompetitionAsync(host, organizer, "NoRefresh");

        var response = await CorrectEvaluationAsync(organizer, closed.CompetitionId, closed.Entries[0].EvaluationId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, closed.CompetitionId));
        Assert.Equal(0, await MassTransitDb.OutboxRowCountAsync(ConnectionString, DispatchDb.RefreshResultsEntity, closed.CompetitionId));
        Assert.Equal(0, await DispatchDb.PipelineCountAsync(ConnectionString, closed.CompetitionId));
    }

    [Fact]
    public async Task TheSameMessageIdDeliveredThreeTimesRecordsTheRefreshOnce()
    {
        await using var messaging = NewMessagingHost();
        var host = messaging.Factory;
        using var organizer = OrganizerClient(host, NewOrganizerSub());
        var closed = await SeedClosedCompetitionAsync(host, organizer, "RefreshRedelivery");
        await SeedCompetitionStateAsync(host.Services, closed.CompetitionId, CompetitionState.Finalized);
        await SeedUnfinishedPipelineAsync(closed.CompetitionId);
        var entry = closed.Entries[0];
        var messageId = Guid.NewGuid();

        for (var delivery = 0; delivery < 3; delivery++)
        {
            await PublishWithIdAsync(
                host.Services, new EvaluationCorrected(closed.CompetitionId, entry.EntryId, entry.EvaluationId), messageId);
        }

        await EventualAssert.EqualAsync(
            1, async () => (await PendingAsync(closed.CompetitionId)).Count, "the entry is in the pending list", EventualAssert.PipelineTimeout);
        await AwaitConsumedAsync(messageId);
        await EventualAssert.OutboxDrainedAsync(ConnectionString, EventualAssert.PipelineTimeout);
        Assert.Equal(entry.EntryId, Assert.Single(await PendingAsync(closed.CompetitionId)));
        Assert.Equal(1, await MassTransitDb.ConsumedCountAsync(ConnectionString, messageId));
    }

    [Fact]
    public async Task ACorrectionThatDoesNotCommitStoresNoMessageAndALaterOneStoresExactlyOne()
    {
        await using var messaging = NewMessagingHost(holdOutbox: true);
        var host = messaging.Factory;
        using var organizer = OrganizerClient(host, NewOrganizerSub());
        var closed = await SeedClosedCompetitionAsync(host, organizer, "RefreshRollback");
        await SeedCompetitionStateAsync(host.Services, closed.CompetitionId, CompetitionState.Finalized);
        var evaluationId = closed.Entries[0].EvaluationId;

        messaging.Failure.Arm();
        var failed = await CorrectEvaluationAsync(organizer, closed.CompetitionId, evaluationId);
        messaging.Failure.Disarm();

        Assert.False(failed.IsSuccessStatusCode);
        Assert.Equal(0, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, closed.CompetitionId));

        Assert.Equal(HttpStatusCode.OK, (await CorrectEvaluationAsync(organizer, closed.CompetitionId, evaluationId)).StatusCode);
        Assert.Equal(1, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, closed.CompetitionId));
        Assert.Equal(0, await MassTransitDb.OutboxRowCountAsync(ConnectionString, DispatchDb.RefreshResultsEntity, closed.CompetitionId));
    }

    [Fact]
    public async Task ARestartBetweenCommitAndDeliveryStillRecordsTheRefresh()
    {
        Guid competitionId;
        Guid entryId;
        Guid messageId;
        await using (var held = NewMessagingHost(holdOutbox: true))
        {
            using var organizer = OrganizerClient(held.Factory, NewOrganizerSub());
            var closed = await SeedClosedCompetitionAsync(held.Factory, organizer, "RefreshRestart");
            competitionId = closed.CompetitionId;
            entryId = closed.Entries[0].EntryId;
            await SeedCompetitionStateAsync(held.Services, competitionId, CompetitionState.Finalized);
            await SeedUnfinishedPipelineAsync(competitionId);

            Assert.Equal(HttpStatusCode.OK, (await CorrectEvaluationAsync(organizer, competitionId, closed.Entries[0].EvaluationId)).StatusCode);

            Assert.Equal(1, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, competitionId));
            messageId = await MassTransitDb.OutboxMessageIdAsync(ConnectionString, Entity, competitionId);
            Assert.Empty(await PendingAsync(competitionId));
        }

        await using var running = NewMessagingHost();
        _ = running.Services;

        await EventualAssert.EqualAsync(
            1, async () => (await PendingAsync(competitionId)).Count, "the refresh was recorded", EventualAssert.PipelineTimeout);
        await EventualAssert.EqualAsync(
            1L, () => MassTransitDb.ConsumedCountAsync(ConnectionString, messageId), "message consumed once", EventualAssert.PipelineTimeout);
        Assert.Equal(entryId, Assert.Single(await PendingAsync(competitionId)));
    }
}
