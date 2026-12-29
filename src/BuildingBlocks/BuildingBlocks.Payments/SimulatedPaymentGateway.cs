using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Stripe;

namespace BuildingBlocks.Payments;

/// <summary>
/// In-memory provider for automated tests, with no network and predictable ids, except those of its notifications: a database
/// that outlives the process ignores one that it has seen before. It signs its notifications like the real
/// one, so they are read through the real verification. It forgets everything when the process stops, except that an account
/// id it gave out is still accepted afterwards, as an account that has not completed the onboarding.
/// </summary>
internal sealed class SimulatedPaymentGateway(string webhookSecret, TimeProvider time) : IPaymentGateway, IPaymentSimulator
{
    public const string DefaultWebhookSecret = "whsec_simulated";

    private const string AccountPrefix = "acct_sim_";

    private readonly Lock gate = new();
    private readonly Dictionary<string, (bool Charges, bool Details)> accounts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Page> pages = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Account, string Key), Page> pagesByKey = [];

    public Task<ConnectedAccount> CreateConnectedAccountAsync(ConnectedAccountRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Run(() =>
        {
            // Derived from the key, so that it is the same account after a restart too.
            var id = request.IdempotencyKey is { } key
                ? AccountPrefix + Digest(key)
                : Id("acct", accounts.Count + 1);
            accounts.TryAdd(id, default);
            return new ConnectedAccount(id);
        }, cancellationToken);
    }

    // Asking for the link stands for completing the onboarding: there is no page to fill in.
    public Task<OnboardingLink> CreateOnboardingLinkAsync(OnboardingLinkRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Run(() =>
        {
            _ = Status(request.ConnectedAccountId);
            accounts[request.ConnectedAccountId] = (true, true);
            return new OnboardingLink(
                new Uri($"https://payments.simulated.invalid/onboarding/{request.ConnectedAccountId}"),
                time.GetUtcNow().AddMinutes(5));
        }, cancellationToken);
    }

    public Task<ConnectedAccountStatus> GetAccountStatusAsync(string connectedAccountId, CancellationToken cancellationToken = default) =>
        Run(() => Status(connectedAccountId), cancellationToken);

    public Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken = default)
    {
        CheckoutRequestRules.Check(request);
        return Run(() =>
        {
            var fingerprint = JsonSerializer.Serialize(request);
            var key = (request.ConnectedAccountId, request.IdempotencyKey);
            if (pagesByKey.TryGetValue(key, out var existing))
            {
                return string.Equals(existing.Fingerprint, fingerprint, StringComparison.Ordinal)
                    ? existing.Session
                    : throw Rejected("The idempotency key was used for another request.");
            }

            if (!Status(request.ConnectedAccountId).ChargesEnabled)
            {
                throw Rejected("The connected account cannot charge.");
            }

            var lifetime = request.ExpiresAt - time.GetUtcNow();
            if (lifetime < CheckoutRequest.MinimumLifetime || lifetime > CheckoutRequest.MaximumLifetime)
            {
                throw Rejected("The expiry is out of range.");
            }

            // Not a counter: it would repeat ids after a restart.
            var id = "cs_sim_" + Digest($"{request.ConnectedAccountId}/{request.IdempotencyKey}");
            var session = new CheckoutSession(id, new Uri($"https://payments.simulated.invalid/checkout/{id}"), request.ExpiresAt);
            var page = new Page(request, fingerprint, session);
            pages.Add(id, page);
            pagesByKey.Add(key, page);
            return session;
        }, cancellationToken);
    }

    public Task ExpireCheckoutAsync(string connectedAccountId, string checkoutId, CancellationToken cancellationToken = default) =>
        Run(() =>
        {
            var page = Find(connectedAccountId, checkoutId);
            if (page.State != CheckoutState.Open)
            {
                throw Rejected("The page cannot be expired.");
            }

            page.State = CheckoutState.Expired;
            return true;
        }, cancellationToken);

    public Task<CheckoutState> GetCheckoutStateAsync(
        string connectedAccountId, string checkoutId, CancellationToken cancellationToken = default) =>
        Run(() => Find(connectedAccountId, checkoutId).State, cancellationToken);

    public PaymentNotification ReadWebhook(ReadOnlyMemory<byte> payload, string? signatureHeader) =>
        WebhookReader.Read(payload, signatureHeader, webhookSecret, time);

    public SignedNotification NotifyCheckoutCompleted(string checkoutId) =>
        NotifyPage(checkoutId, "checkout.session.completed", CheckoutState.Paid);

    public SignedNotification NotifyCheckoutExpired(string checkoutId) =>
        NotifyPage(checkoutId, "checkout.session.expired", CheckoutState.Expired);

    public void SetAccountStatus(string connectedAccountId, bool chargesEnabled, bool detailsSubmitted)
    {
        lock (gate)
        {
            _ = Status(connectedAccountId);
            accounts[connectedAccountId] = (chargesEnabled, detailsSubmitted);
        }
    }

    public SignedNotification NotifyAccountUpdated(string connectedAccountId)
    {
        lock (gate)
        {
            var status = Status(connectedAccountId);
            return Sign("account.updated", connectedAccountId, new
            {
                id = connectedAccountId,
                charges_enabled = status.ChargesEnabled,
                details_submitted = status.DetailsSubmitted,
            });
        }
    }

    private SignedNotification NotifyPage(string checkoutId, string type, CheckoutState state)
    {
        lock (gate)
        {
            var page = Find(checkoutId);
            if (page.State != CheckoutState.Open && page.State != state)
            {
                throw Rejected("A page cannot be both paid and expired.");
            }

            page.State = state;
            var request = page.Request;
            return Sign(type, request.ConnectedAccountId, new
            {
                id = checkoutId,
                payment_status = state == CheckoutState.Paid ? "paid" : "unpaid",
                amount_total = request.AmountPerUnitCents * request.Quantity,
                currency = CheckoutRequestRules.Currency(request),
                payment_intent = state == CheckoutState.Paid ? "pi_sim_" + Digest(checkoutId) : null,
                metadata = request.Metadata,
            });
        }
    }

    private SignedNotification Sign(string type, string account, object data)
    {
        var json = JsonSerializer.Serialize(new { id = $"evt_sim_{Guid.NewGuid():N}", type, account, data = new { @object = data } });
        var header = EventUtility.GenerateSignatureHeader(json, webhookSecret, time.GetUtcNow().ToUnixTimeSeconds());
        return new SignedNotification(Encoding.UTF8.GetBytes(json), header);
    }

    private Task<T> Run<T>(Func<T> operation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            lock (gate)
            {
                return Task.FromResult(operation());
            }
        }
        catch (PaymentException exception)
        {
            return Task.FromException<T>(exception);
        }
    }

    private ConnectedAccountStatus Status(string account)
    {
        if (!accounts.TryGetValue(account, out var status) && !account.StartsWith(AccountPrefix, StringComparison.Ordinal))
        {
            throw Rejected("Unknown connected account.");
        }

        return new ConnectedAccountStatus(account, status.Charges, status.Details);
    }

    private Page Find(string checkoutId) =>
        pages.TryGetValue(checkoutId, out var page) ? page : throw Rejected("Unknown payment page.");

    private Page Find(string connectedAccountId, string checkoutId)
    {
        var page = Find(checkoutId);
        return string.Equals(page.Request.ConnectedAccountId, connectedAccountId, StringComparison.Ordinal)
            ? page
            : throw Rejected("Unknown payment page.");
    }

    private static string Digest(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    private static string Id(string prefix, int number) => $"{prefix}_sim_{number.ToString(CultureInfo.InvariantCulture)}";

    private static PaymentException Rejected(string message) => new(PaymentError.Rejected, message);

    private sealed class Page(CheckoutRequest request, string fingerprint, CheckoutSession session)
    {
        public CheckoutRequest Request { get; } = request;

        public string Fingerprint { get; } = fingerprint;

        public CheckoutSession Session { get; } = session;

        public CheckoutState State { get; set; }
    }
}
