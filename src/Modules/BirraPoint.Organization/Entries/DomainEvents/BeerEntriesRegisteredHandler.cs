using BirraPoint.Common.Messaging;
using BirraPoint.Organization.Entries.Jobs;
using MediatR;

namespace BirraPoint.Organization.Entries.DomainEvents;

/// <summary>Stages the confirmation message in the shared outbox with the registration (FR-244).</summary>
internal sealed class BeerEntriesRegisteredHandler(IOutboxPublisher background)
    : INotificationHandler<Domain.BeerEntriesRegistered>
{
    public Task Handle(Domain.BeerEntriesRegistered notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return background.PublishAsync(
            new SendEntryConfirmation(notification.ParticipantId, notification.SubmissionId), cancellationToken);
    }
}
