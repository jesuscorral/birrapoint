using BirraPoint.Common.Domain;

namespace BirraPoint.Organization.Domain;

/// <summary>The beers of a payment hold their places until <paramref name="ReservedUntil"/> (FR-299).</summary>
internal sealed record EntryPaymentReserved(Guid PaymentId, DateTimeOffset ReservedUntil) : IDomainEvent;

/// <summary>A payment was charged and its beers could not be registered (FR-318).</summary>
internal sealed record EntryPaymentRefundDue(Guid PaymentId) : IDomainEvent;
