using BirraPoint.Common.Messaging;
using BirraPoint.Contracts.Organization.IntegrationEvents;
using MediatR;

namespace BirraPoint.Organization.Judges.DomainEvents;

/// <summary>Stages the integration event with the email change so Judging can alert the organizers afterwards (FR-082).</summary>
internal sealed class JudgeEmailChangedHandler(IOutboxPublisher integrationEvents)
    : INotificationHandler<Domain.JudgeEmailChangedEvent>
{
    public Task Handle(Domain.JudgeEmailChangedEvent notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return integrationEvents.PublishAsync(new JudgeEmailChanged(notification.CompetitionId, notification.JudgeId), cancellationToken);
    }
}
