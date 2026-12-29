using MassTransit;

namespace BirraPoint.Organization.EntryPayments.Jobs;

/// <summary>Background message: tell one side that a charge has to be returned (FR-319). One message each, so that
/// repeating a failed email never sends the other again.</summary>
[EntityName("organization.send-refund-notice")]
[MessageUrn("birrapoint:organization.send-refund-notice:v1")]
internal sealed record SendRefundNotice(Guid PaymentId, RefundNoticeRecipient Recipient);

internal enum RefundNoticeRecipient
{
    Organizer,
    Brewer,
}
