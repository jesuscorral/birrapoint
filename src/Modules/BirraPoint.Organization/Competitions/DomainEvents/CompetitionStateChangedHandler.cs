using BirraPoint.Common.Messaging;
using BirraPoint.Common.Realtime;
using BirraPoint.Organization.Domain;
using MediatR;

namespace BirraPoint.Organization.Competitions.DomainEvents;

/// <summary>Tells the organizers' dashboard the competition changed state. Queued for after the commit, so a rolled-back
/// change never reaches a client (contracts/signalr-hub.md §Delivery semantics, FR-131).</summary>
internal sealed class CompetitionStateChangedHandler(IEventPublisher eventPublisher, IAfterCommit afterCommit)
    : INotificationHandler<CompetitionStateChanged>
{
    public Task Handle(CompetitionStateChanged notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        afterCommit.Enqueue(() => eventPublisher.PublishToOrganizersAsync(
            notification.CompetitionId,
            "CompetitionStateChanged",
            new { competitionId = notification.CompetitionId, state = notification.State },
            CancellationToken.None));
        return Task.CompletedTask;
    }
}
