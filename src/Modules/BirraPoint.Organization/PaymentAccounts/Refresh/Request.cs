using BirraPoint.Common.Modules;

namespace BirraPoint.Organization.PaymentAccounts.Refresh;

/// <summary>Reads the status of the caller's connected account from Stripe and stores it (FR-282).</summary>
internal sealed record Request : ICommand<Response>;
