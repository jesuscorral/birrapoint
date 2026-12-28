using BirraPoint.Common.Modules;

namespace BirraPoint.Organization.EntryPayments.Cancel;

/// <summary>False when the caller has no such payment.</summary>
internal sealed record Request(Guid PaymentId) : ICommand<bool>;
