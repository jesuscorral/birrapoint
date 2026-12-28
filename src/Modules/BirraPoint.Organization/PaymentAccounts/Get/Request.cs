using BirraPoint.Common.Modules;

namespace BirraPoint.Organization.PaymentAccounts.Get;

/// <summary>The stored status of the caller's connected account (FR-281).</summary>
internal sealed record Request : IQuery<Response>;
