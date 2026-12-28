namespace BuildingBlocks.Payments;

/// <summary>Used when there are no keys: the application runs, and only using payments fails.</summary>
internal sealed class DisabledPaymentGateway : IPaymentGateway
{
    public Task<ConnectedAccount> CreateConnectedAccountAsync(ConnectedAccountRequest request, CancellationToken cancellationToken = default) =>
        Task.FromException<ConnectedAccount>(NotConfigured());

    public Task<OnboardingLink> CreateOnboardingLinkAsync(OnboardingLinkRequest request, CancellationToken cancellationToken = default) =>
        Task.FromException<OnboardingLink>(NotConfigured());

    public Task<ConnectedAccountStatus> GetAccountStatusAsync(string connectedAccountId, CancellationToken cancellationToken = default) =>
        Task.FromException<ConnectedAccountStatus>(NotConfigured());

    public Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken = default) =>
        Task.FromException<CheckoutSession>(NotConfigured());

    public Task ExpireCheckoutAsync(string connectedAccountId, string checkoutId, CancellationToken cancellationToken = default) =>
        Task.FromException(NotConfigured());

    public Task<CheckoutState> GetCheckoutStateAsync(string connectedAccountId, string checkoutId, CancellationToken cancellationToken = default) =>
        Task.FromException<CheckoutState>(NotConfigured());

    public PaymentNotification ReadWebhook(ReadOnlyMemory<byte> payload, string? signatureHeader) => throw NotConfigured();

    private static PaymentException NotConfigured() => new(PaymentError.NotConfigured, "Payments are not configured.");
}
