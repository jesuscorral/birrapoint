using BirraPoint.Common.Messaging;
using BirraPoint.Common.Realtime;
using BirraPoint.Publication.Domain;

namespace BirraPoint.Publication.Dispatch.Jobs;

/// <summary>`{ jobType, status, detail? }` per contracts/signalr-hub.md's `DispatchProgress` event (FR-138).</summary>
internal sealed record DispatchProgressPayload(string JobType, string Status, string? Detail);

/// <summary>
/// Tells the competition's organizers a pipeline step changed state (FR-138). The push is queued for after the commit of the
/// unit of work it was called in, so a rolled-back change never reaches a client (signalr-hub.md §Delivery semantics).
/// </summary>
internal sealed class DispatchProgressNotifier(IEventPublisher eventPublisher, IAfterCommit afterCommit)
{
    public void Notify(Guid competitionId, string jobType, DispatchStatus status, string? detail = null) =>
        afterCommit.Enqueue(() => eventPublisher.PublishToOrganizersAsync(
            competitionId,
            CompetitionEvents.DispatchProgress,
            new DispatchProgressPayload(jobType, status.ToString(), detail),
            CancellationToken.None));
}
