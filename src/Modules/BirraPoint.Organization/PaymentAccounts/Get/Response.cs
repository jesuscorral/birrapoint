namespace BirraPoint.Organization.PaymentAccounts.Get;

/// <summary>Never carries the identifier of the account (FR-280).</summary>
internal sealed record Response(bool Connected, bool DetailsSubmitted, bool ChargesEnabled);
