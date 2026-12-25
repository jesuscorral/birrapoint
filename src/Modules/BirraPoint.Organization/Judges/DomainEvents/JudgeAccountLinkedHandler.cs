using BirraPoint.Common.Messaging;
using BirraPoint.Contracts.Organization.IntegrationEvents;
using BirraPoint.Organization.Domain;
using MediatR;

namespace BirraPoint.Organization.Judges.DomainEvents;

/// <summary>Stages the integration event with the link, so flags and alerts follow it (FR-248).</summary>
internal sealed class JudgeAccountLinkedHandler(IOutboxPublisher integrationEvents) : INotificationHandler<JudgeAccountLinked>
{
    public Task Handle(JudgeAccountLinked notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return integrationEvents.PublishAsync(
            new JudgeOwnershipChanged(notification.CompetitionId, notification.JudgeId), cancellationToken);
    }
}
