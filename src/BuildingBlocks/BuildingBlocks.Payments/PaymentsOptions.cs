namespace BuildingBlocks.Payments;

/// <summary>
/// Payment settings, read from <c>Payments:Provider</c>, <c>Stripe:SecretKey</c> and <c>Stripe:WebhookSecret</c> and
/// validated when the host starts. Without the two keys payments are off.
/// </summary>
public sealed class PaymentsOptions
{
    /// <summary>The default provider.</summary>
    public const string StripeProvider = "Stripe";

    /// <summary>The provider for automated tests, refused in production.</summary>
    public const string SimulatedProvider = "Simulated";

    /// <summary><see cref="StripeProvider"/> (when absent) or <see cref="SimulatedProvider"/>.</summary>
    public string? Provider { get; set; }

    /// <summary>API key of the platform account. Never logged.</summary>
    public string? SecretKey { get; set; }

    /// <summary>Signing secret of the webhook endpoint. Never logged.</summary>
    public string? WebhookSecret { get; set; }
}
