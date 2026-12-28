namespace BirraPoint.Organization.PaymentAccounts.Refresh;

/// <summary><paramref name="Refreshed"/> is false when Stripe could not be asked and this is the last stored status.</summary>
internal sealed record Response(bool Connected, bool DetailsSubmitted, bool ChargesEnabled, bool Refreshed);
