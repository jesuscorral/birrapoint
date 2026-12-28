using BirraPoint.Common.Modules;

namespace BirraPoint.Organization.EntryPayments.Continue;

/// <summary>Null when the caller has no such payment.</summary>
internal sealed record Request(Guid PaymentId) : ICommand<Response?>;
