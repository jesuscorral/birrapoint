using BirraPoint.Common.Modules;

namespace BirraPoint.Organization.EntryPayments.Get;

/// <summary>Null when the caller has no such payment.</summary>
internal sealed record Request(Guid PaymentId) : IQuery<Response?>;
