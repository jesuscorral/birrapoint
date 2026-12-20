using BirraPoint.Common.Messaging;
using BirraPoint.Organization.Judges.Jobs;
using MediatR;

namespace BirraPoint.Organization.Judges.DomainEvents;

/// <summary>Stages the provisioning message in the shared outbox with the registration, so it leaves with the commit and a
/// rolled-back registration provisions nobody (FR-140).</summary>
internal sealed class JudgeAccountRequestedHandler(IOutboxPublisher background)
    : INotificationHandler<Domain.JudgeAccountRequested>
{
    public Task Handle(Domain.JudgeAccountRequested notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return background.PublishAsync(new ProvisionJudgeAccount(notification.JudgeId), cancellationToken);
    }
}
