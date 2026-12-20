using BirraPoint.Common.Messaging;
using BirraPoint.Organization.Judges.Jobs;
using MediatR;

namespace BirraPoint.Organization.Judges.DomainEvents;

/// <summary>Stages the send message in the shared outbox with the change that queued it (FR-140).</summary>
internal sealed class InvitationSendQueuedHandler(IOutboxPublisher background)
    : INotificationHandler<Domain.InvitationSendQueued>
{
    public Task Handle(Domain.InvitationSendQueued notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return background.PublishAsync(new SendInvitation(notification.CompetitionId, notification.JudgeId, notification.QueuedAt), cancellationToken);
    }
}
