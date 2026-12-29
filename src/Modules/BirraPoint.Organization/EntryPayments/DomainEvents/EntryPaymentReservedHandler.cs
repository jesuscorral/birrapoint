using BirraPoint.Common.Messaging;
using BirraPoint.Organization.EntryPayments.Jobs;
using MediatR;

namespace BirraPoint.Organization.EntryPayments.DomainEvents;

/// <summary>Leaves with each reservation the message that ends it (FR-316). There is no periodic work that looks for
/// payments left behind, which would keep the cloud database awake (ADR-0025).</summary>
internal sealed class EntryPaymentReservedHandler(IOutboxPublisher background, TimeProvider timeProvider)
    : INotificationHandler<Domain.EntryPaymentReserved>
{
    public Task Handle(Domain.EntryPaymentReserved notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return background.PublishAsync(
            new ExpireEntryPayment(notification.PaymentId), notification.ReservedUntil - timeProvider.GetUtcNow(), cancellationToken);
    }
}
