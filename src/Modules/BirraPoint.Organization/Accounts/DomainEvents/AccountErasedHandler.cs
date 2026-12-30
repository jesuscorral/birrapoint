using BirraPoint.Common.Messaging;
using BirraPoint.Organization.Accounts.Jobs;
using MediatR;

namespace BirraPoint.Organization.Accounts.DomainEvents;

/// <summary>Leaves with the erasure the message that closes the account (FR-352).</summary>
internal sealed class AccountErasedHandler(IOutboxPublisher background) : INotificationHandler<Domain.AccountErased>
{
    public Task Handle(Domain.AccountErased notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return background.PublishAsync(new CloseErasedAccount(notification.ErasureId), cancellationToken);
    }
}
