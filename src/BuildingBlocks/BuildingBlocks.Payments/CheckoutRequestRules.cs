namespace BuildingBlocks.Payments;

internal static class CheckoutRequestRules
{
    public static void Check(CheckoutRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ConnectedAccountId)
            || string.IsNullOrWhiteSpace(request.Description)
            || string.IsNullOrWhiteSpace(request.Currency)
            || string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            throw new ArgumentException("The account, description, currency and idempotency key are required.", nameof(request));
        }

        if (request.AmountPerUnitCents <= 0 || request.Quantity <= 0 || request.ApplicationFeeCents < 0)
        {
            throw new ArgumentException("The amount and quantity must be positive and the fee not negative.", nameof(request));
        }
    }

    /// <summary>The form the provider uses for a currency code.</summary>
#pragma warning disable CA1308 // The provider's currency codes are lower case.
    public static string Currency(CheckoutRequest request) => request.Currency.ToLowerInvariant();
#pragma warning restore CA1308
}
