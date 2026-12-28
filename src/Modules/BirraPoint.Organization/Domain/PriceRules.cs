namespace BirraPoint.Organization.Domain;

/// <summary>Limits of the price per beer, in euro cents (FR-289).</summary>
internal static class PriceRules
{
    /// <summary>The least the payment provider charges.</summary>
    public const int MinCents = 50;

    public const int MaxCents = 50_000;

    public const string Currency = "EUR";
}
