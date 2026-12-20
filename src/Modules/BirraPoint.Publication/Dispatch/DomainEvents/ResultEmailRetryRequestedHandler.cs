using BirraPoint.Common.Messaging;
using BirraPoint.Publication.Dispatch.Jobs;
using BirraPoint.Publication.Domain;
using MediatR;

namespace BirraPoint.Publication.Dispatch.DomainEvents;

/// <summary>Stages a fresh <see cref="SendResultEmail"/> in the shared outbox with the retry that requested it (FR-137).</summary>
internal sealed class ResultEmailRetryRequestedHandler(IOutboxPublisher background)
    : INotificationHandler<ResultEmailRetryRequested>
{
    public Task Handle(ResultEmailRetryRequested notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return background.PublishAsync(new SendResultEmail(notification.CompetitionId, notification.ParticipantId), cancellationToken);
    }
}
