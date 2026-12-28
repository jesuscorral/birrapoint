using MassTransit;

namespace BirraPoint.Organization.EntryPayments.Jobs;

/// <summary>Background message, delivered when the places of a payment end: expire it if nobody paid (FR-316).</summary>
[EntityName("organization.expire-entry-payment")]
[MessageUrn("birrapoint:organization.expire-entry-payment:v1")]
internal sealed record ExpireEntryPayment(Guid PaymentId);
