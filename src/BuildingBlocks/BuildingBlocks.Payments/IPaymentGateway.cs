namespace BuildingBlocks.Payments;

/// <summary>
/// Card payments on behalf of connected accounts (direct charges, hosted payment page). Card data never passes through
/// the application. Every operation fails with a <see cref="PaymentException"/>.
/// </summary>
public interface IPaymentGateway
{
    /// <summary>Creates a connected account. No account kind is assumed: only what the request says is sent.</summary>
    Task<ConnectedAccount> CreateConnectedAccountAsync(ConnectedAccountRequest request, CancellationToken cancellationToken = default);

    /// <summary>Creates a single-use page where the holder of the account completes the onboarding.</summary>
    Task<OnboardingLink> CreateOnboardingLinkAsync(OnboardingLinkRequest request, CancellationToken cancellationToken = default);

    /// <summary>Reads whether the account can charge.</summary>
    Task<ConnectedAccountStatus> GetAccountStatusAsync(string connectedAccountId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a hosted payment page as a direct charge to the connected account. Sending the same request with the same
    /// <see cref="CheckoutRequest.IdempotencyKey"/> again returns the same page.
    /// </summary>
    Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken = default);

    /// <summary>Closes a payment page so that it can no longer be paid. A page already paid or expired is rejected.</summary>
    Task ExpireCheckoutAsync(string connectedAccountId, string checkoutId, CancellationToken cancellationToken = default);

    /// <summary>Reads whether a payment page is open, paid or expired.</summary>
    Task<CheckoutState> GetCheckoutStateAsync(string connectedAccountId, string checkoutId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Verifies the signature over <paramref name="payload"/>, the exact bytes of the request body, and only then reads it.
    /// A missing, wrong or old signature fails with <see cref="PaymentError.InvalidNotification"/>.
    /// </summary>
    PaymentNotification ReadWebhook(ReadOnlyMemory<byte> payload, string? signatureHeader);
}
