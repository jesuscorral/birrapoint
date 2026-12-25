namespace BuildingBlocks.Payments;

/// <summary>
/// Builds the signed notifications the provider would send. Registered only with the simulated provider, for automated
/// tests; <see cref="IPaymentGateway.ReadWebhook"/> verifies them like real ones.
/// </summary>
public interface IPaymentSimulator
{
    /// <summary>The brewer paid the page.</summary>
    SignedNotification NotifyCheckoutCompleted(string checkoutId);

    /// <summary>The page reached its expiry without payment.</summary>
    SignedNotification NotifyCheckoutExpired(string checkoutId);

    /// <summary>The current state of a connected account.</summary>
    SignedNotification NotifyAccountUpdated(string connectedAccountId);
}
