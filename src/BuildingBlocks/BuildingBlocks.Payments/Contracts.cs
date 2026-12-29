namespace BuildingBlocks.Payments;

/// <summary>
/// What to create a connected account with. Absent values are left to the provider. To retry a request without creating a
/// second account, send the same <paramref name="IdempotencyKey"/> again; without one, only the automatic retries are safe.
/// </summary>
/// <param name="Country">ISO 3166-1 alpha-2 code. It cannot be changed later.</param>
/// <param name="Email">Contact address of the holder.</param>
/// <param name="Dashboard">Dashboard the holder gets, as the provider names it. It cannot be changed later.</param>
/// <param name="FeesCollector">Who collects the provider's fees from the account.</param>
/// <param name="LossesCollector">Who answers for negative balances.</param>
/// <param name="CardPayments">Whether to ask for card payments, so that the onboarding collects what they need.</param>
/// <param name="Metadata">Caller references.</param>
/// <param name="IdempotencyKey">Identifies the request across retries.</param>
public sealed record ConnectedAccountRequest(
    string? Country = null,
    string? Email = null,
    string? Dashboard = null,
    string? FeesCollector = null,
    string? LossesCollector = null,
    bool CardPayments = false,
    IReadOnlyDictionary<string, string>? Metadata = null,
    string? IdempotencyKey = null);

/// <summary>A connected account.</summary>
public sealed record ConnectedAccount(string Id);

/// <summary>Where the provider sends the holder of the account after, or instead of, completing the onboarding.</summary>
public sealed record OnboardingLinkRequest(string ConnectedAccountId, Uri RefreshUrl, Uri ReturnUrl);

/// <summary>A single-use onboarding page.</summary>
public sealed record OnboardingLink(Uri Url, DateTimeOffset ExpiresAt);

/// <summary>Whether a connected account can take charges.</summary>
public sealed record ConnectedAccountStatus(string ConnectedAccountId, bool ChargesEnabled, bool DetailsSubmitted);

/// <summary>A hosted payment page to create.</summary>
public sealed record CheckoutRequest
{
    /// <summary>The shortest time a page can live, counted from its creation by the provider.</summary>
    public static readonly TimeSpan MinimumLifetime = TimeSpan.FromMinutes(30);

    /// <summary>The longest time a page can live.</summary>
    public static readonly TimeSpan MaximumLifetime = TimeSpan.FromHours(24);

    /// <summary>The account that takes the charge.</summary>
    public required string ConnectedAccountId { get; init; }

    /// <summary>What the buyer sees on the page.</summary>
    public required string Description { get; init; }

    /// <summary>Price of one unit, in the smallest unit of the currency (cents).</summary>
    public required long AmountPerUnitCents { get; init; }

    /// <summary>ISO 4217 code.</summary>
    public required string Currency { get; init; }

    /// <summary>Number of units.</summary>
    public required int Quantity { get; init; }

    /// <summary>Makes a repeated request safe. Derive it from the payment being made.</summary>
    public required string IdempotencyKey { get; init; }

    /// <summary>
    /// When the page stops accepting payment, between <see cref="MinimumLifetime"/> and <see cref="MaximumLifetime"/> after
    /// the provider creates it: leave a margin over the minimum. A repeat with the same key must carry the same value, so
    /// keep it with the payment instead of computing it again.
    /// </summary>
    public required DateTimeOffset ExpiresAt { get; init; }

    /// <summary>Where the buyer goes after paying. Reaching it proves nothing: only the notification does.</summary>
    public required Uri SuccessUrl { get; init; }

    /// <summary>Where the buyer goes back to without paying.</summary>
    public required Uri CancelUrl { get; init; }

    /// <summary>Caller references, returned in the notifications of this page.</summary>
    public IReadOnlyDictionary<string, string> Metadata { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Fee for the platform on the whole charge, in cents. None when absent.</summary>
    public long? ApplicationFeeCents { get; init; }
}

/// <summary>A hosted payment page.</summary>
public sealed record CheckoutSession(string Id, Uri Url, DateTimeOffset ExpiresAt);

/// <summary>Whether a payment page can still be paid.</summary>
public enum CheckoutState
{
    /// <summary>It can be paid.</summary>
    Open,

    /// <summary>The buyer completed it.</summary>
    Paid,

    /// <summary>It expired or was closed without payment.</summary>
    Expired,
}

/// <summary>What a notification is about.</summary>
public enum PaymentNotificationType
{
    /// <summary>A valid notification of a type this library does not read.</summary>
    Unknown,

    /// <summary>The buyer paid the page. Check <see cref="CheckoutNotification.IsPaid"/>.</summary>
    CheckoutCompleted,

    /// <summary>The page expired.</summary>
    CheckoutExpired,

    /// <summary>A connected account changed.</summary>
    AccountUpdated,
}

/// <summary>The payment page a notification talks about.</summary>
/// <param name="CheckoutId">The page.</param>
/// <param name="IsPaid">Whether the money was taken.</param>
/// <param name="AmountTotalCents">The total of the page.</param>
/// <param name="Currency">Its currency, in the provider's lower case.</param>
/// <param name="Metadata">What the page was created with.</param>
/// <param name="PaymentIntentId">The provider's reference of the charge, with which it is found there. Null until paid.</param>
public sealed record CheckoutNotification(
    string CheckoutId, bool IsPaid, long? AmountTotalCents, string? Currency, IReadOnlyDictionary<string, string> Metadata,
    string? PaymentIntentId = null);

/// <summary>A verified notification. <see cref="Id"/> identifies it across redeliveries.</summary>
public sealed record PaymentNotification(
    string Id,
    PaymentNotificationType Type,
    string ProviderType,
    string? ConnectedAccountId,
    CheckoutNotification? Checkout = null,
    ConnectedAccountStatus? Account = null);

/// <summary>A notification as it arrives: the body and the value of the signature header.</summary>
public sealed record SignedNotification(ReadOnlyMemory<byte> Payload, string SignatureHeader);
