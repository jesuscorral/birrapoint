using BirraPoint.Common.Modules;

namespace BirraPoint.Organization.PaymentAccounts.Connect;

/// <summary>Starts or resumes the connection of the caller's Stripe account (FR-276).</summary>
internal sealed record Request : ICommand<Response>;
