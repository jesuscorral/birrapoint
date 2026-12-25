namespace BuildingBlocks.Payments.Tests;

internal static class TestData
{
    public const string SecretKey = "sk_test_unit_tests_secret";
    public const string WebhookSecret = "whsec_unit_tests_secret";

    public static CheckoutRequest Checkout(string account = "acct_1", string key = "payment-1", DateTimeOffset? expiresAt = null) => new()
    {
        ConnectedAccountId = account,
        Description = "Two entries",
        AmountPerUnitCents = 1250,
        Currency = "EUR",
        Quantity = 2,
        IdempotencyKey = key,
        ExpiresAt = expiresAt ?? DateTimeOffset.UtcNow.AddMinutes(31),
        SuccessUrl = new Uri("https://app.example/paid"),
        CancelUrl = new Uri("https://app.example/cancelled"),
        Metadata = new Dictionary<string, string>(StringComparer.Ordinal) { ["payment"] = "42" },
    };
}
