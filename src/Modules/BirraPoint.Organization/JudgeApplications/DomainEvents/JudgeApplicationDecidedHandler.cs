using BirraPoint.Common.Messaging;
using BirraPoint.Organization.JudgeApplications.Jobs;
using MediatR;

namespace BirraPoint.Organization.JudgeApplications.DomainEvents;

/// <summary>Stages the decision email in the shared outbox with the decision itself (FR-222).</summary>
internal sealed class JudgeApplicationDecidedHandler(IOutboxPublisher background)
    : INotificationHandler<Domain.JudgeApplicationDecided>
{
    public Task Handle(Domain.JudgeApplicationDecided notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return background.PublishAsync(
            new SendApplicationDecision(notification.ApplicationId, notification.DecidedAt), cancellationToken);
    }
}
