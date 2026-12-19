using BirraPoint.Common.Messaging;
using BirraPoint.Contracts.Organization.IntegrationEvents;
using MediatR;

namespace BirraPoint.Organization.Competitions.DomainEvents;

/// <summary>Stages the integration event in the shared outbox with the state change, so it leaves with the commit (FR-077);
/// Publication reacts after delivery (FR-036), never inside this transaction.</summary>
internal sealed class CompetitionFinalizedHandler(IOutboxPublisher integrationEvents)
    : INotificationHandler<Domain.CompetitionFinalizedEvent>
{
    public Task Handle(Domain.CompetitionFinalizedEvent notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return integrationEvents.PublishAsync(new CompetitionFinalized(notification.CompetitionId), cancellationToken);
    }
}
