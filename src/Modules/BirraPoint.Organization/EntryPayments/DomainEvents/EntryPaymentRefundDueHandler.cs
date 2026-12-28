using BirraPoint.Common.Messaging;
using BirraPoint.Organization.EntryPayments.Jobs;
using MediatR;

namespace BirraPoint.Organization.EntryPayments.DomainEvents;

/// <summary>Stages the two notices with the change of the payment (FR-319).</summary>
internal sealed class EntryPaymentRefundDueHandler(IOutboxPublisher background) : INotificationHandler<Domain.EntryPaymentRefundDue>
{
    public async Task Handle(Domain.EntryPaymentRefundDue notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        await background.PublishAsync(new SendRefundNotice(notification.PaymentId, RefundNoticeRecipient.Organizer), cancellationToken);
        await background.PublishAsync(new SendRefundNotice(notification.PaymentId, RefundNoticeRecipient.Brewer), cancellationToken);
    }
}
