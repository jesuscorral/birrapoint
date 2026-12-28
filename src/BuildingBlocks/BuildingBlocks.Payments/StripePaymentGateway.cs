using System.Net;
using System.Text.Json;
using Stripe;
using Stripe.Checkout;
using V2Core = Stripe.V2.Core;

namespace BuildingBlocks.Payments;

/// <summary>Stripe Connect with direct charges and hosted Checkout.</summary>
internal sealed class StripePaymentGateway : IPaymentGateway, IDisposable
{
    public const int NetworkRetries = 2;

    private readonly string webhookSecret;
    private readonly HttpClient httpClient;
    private readonly TimeProvider time;
    private readonly StripeClient client;

    public StripePaymentGateway(string secretKey, string webhookSecret, HttpClient httpClient, TimeProvider time)
    {
        this.webhookSecret = webhookSecret;
        this.httpClient = httpClient;
        this.time = time;
        // The SDK retries only what is safe to repeat: it sends an idempotency key with every write.
        client = new StripeClient(
            apiKey: secretKey,
            httpClient: new SystemNetHttpClient(httpClient, NetworkRetries, enableTelemetry: false));
    }

    public async Task<ConnectedAccount> CreateConnectedAccountAsync(ConnectedAccountRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
#pragma warning disable CA1308 // The provider writes country codes in lower case here.
        // Accounts v2: the provider asks new platforms to create accounts with it. Everything else here uses v1, which
        // accepts these accounts.
        var options = new V2Core.AccountCreateOptions
        {
            ContactEmail = request.Email,
            Dashboard = request.Dashboard,
            Identity = request.Country is { } country
                ? new V2Core.AccountCreateIdentityOptions { Country = country.ToLowerInvariant() }
                : null,
            Defaults = request.FeesCollector is null && request.LossesCollector is null
                ? null
                : new V2Core.AccountCreateDefaultsOptions
                {
                    Responsibilities = new V2Core.AccountCreateDefaultsResponsibilitiesOptions
                    {
                        FeesCollector = request.FeesCollector,
                        LossesCollector = request.LossesCollector,
                    },
                },
            Configuration = request.CardPayments ? CardPayments() : null,
            Metadata = request.Metadata is { } metadata ? new Dictionary<string, string>(metadata, StringComparer.Ordinal) : null,
        };
#pragma warning restore CA1308

        var account = await CallAsync(
            () => client.V2.Core.Accounts.CreateAsync(
                options, new RequestOptions { IdempotencyKey = request.IdempotencyKey }, cancellationToken),
            cancellationToken).ConfigureAwait(false);
        return new ConnectedAccount(account.Id);
    }

    public async Task<OnboardingLink> CreateOnboardingLinkAsync(OnboardingLinkRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var options = new AccountLinkCreateOptions
        {
            Account = request.ConnectedAccountId,
            RefreshUrl = request.RefreshUrl.AbsoluteUri,
            ReturnUrl = request.ReturnUrl.AbsoluteUri,
            Type = "account_onboarding",
        };

        var link = await CallAsync(
            () => new AccountLinkService(client).CreateAsync(options, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false);
        return new OnboardingLink(new Uri(link.Url), Utc(link.ExpiresAt));
    }

    public async Task<ConnectedAccountStatus> GetAccountStatusAsync(string connectedAccountId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectedAccountId);

        var account = await CallAsync(
            () => new AccountService(client).GetAsync(connectedAccountId, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false);
        return new ConnectedAccountStatus(account.Id, account.ChargesEnabled, account.DetailsSubmitted);
    }

    public async Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken = default)
    {
        CheckoutRequestRules.Check(request);
        var options = new SessionCreateOptions
        {
            Mode = "payment",
            // Cards only: a delayed method confirms through a later notification that is not read.
            AllowedPaymentMethodTypes = ["card"],
            LineItems =
            [
                new SessionLineItemOptions
                {
                    PriceData = new SessionLineItemPriceDataOptions
                    {
                        Currency = CheckoutRequestRules.Currency(request),
                        UnitAmount = request.AmountPerUnitCents,
                        ProductData = new SessionLineItemPriceDataProductDataOptions { Name = request.Description },
                    },
                    Quantity = request.Quantity,
                },
            ],
            Metadata = new Dictionary<string, string>(request.Metadata, StringComparer.Ordinal),
            ExpiresAt = request.ExpiresAt.UtcDateTime,
            SuccessUrl = request.SuccessUrl.AbsoluteUri,
            CancelUrl = request.CancelUrl.AbsoluteUri,
            PaymentIntentData = request.ApplicationFeeCents is > 0
                ? new SessionPaymentIntentDataOptions { ApplicationFeeAmount = request.ApplicationFeeCents }
                : null,
        };
        var requestOptions = new RequestOptions
        {
            StripeAccount = request.ConnectedAccountId,
            IdempotencyKey = request.IdempotencyKey,
        };

        var session = await CallAsync(
            () => new SessionService(client).CreateAsync(options, requestOptions, cancellationToken), cancellationToken).ConfigureAwait(false);
        return new CheckoutSession(session.Id, new Uri(session.Url), Utc(session.ExpiresAt));
    }

    public async Task ExpireCheckoutAsync(string connectedAccountId, string checkoutId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectedAccountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(checkoutId);
        var requestOptions = new RequestOptions { StripeAccount = connectedAccountId };

        await CallAsync(
            () => new SessionService(client).ExpireAsync(checkoutId, options: null, requestOptions, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<CheckoutState> GetCheckoutStateAsync(
        string connectedAccountId, string checkoutId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectedAccountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(checkoutId);
        var requestOptions = new RequestOptions { StripeAccount = connectedAccountId };

        var session = await CallAsync(
            () => new SessionService(client).GetAsync(checkoutId, options: null, requestOptions, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        return session.Status switch
        {
            "open" => CheckoutState.Open,
            "expired" => CheckoutState.Expired,
            // Cards only: a completed page is a paid one.
            "complete" => CheckoutState.Paid,
            _ => throw new PaymentException(PaymentError.ProviderUnavailable, "The payment provider answered an unknown page state."),
        };
    }

    public PaymentNotification ReadWebhook(ReadOnlyMemory<byte> payload, string? signatureHeader) =>
        WebhookReader.Read(payload, signatureHeader, webhookSecret, time);

    public void Dispose() => httpClient.Dispose();

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static V2Core.AccountCreateConfigurationOptions CardPayments() => new()
    {
        Merchant = new V2Core.AccountCreateConfigurationMerchantOptions
        {
            Capabilities = new V2Core.AccountCreateConfigurationMerchantCapabilitiesOptions
            {
                CardPayments = new V2Core.AccountCreateConfigurationMerchantCapabilitiesCardPaymentsOptions { Requested = true },
            },
        },
    };

    // The provider's exception is never chained: its message can quote the key or the request.
    private static async Task<T> CallAsync<T>(Func<Task<T>> call, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (StripeException exception)
        {
            var status = exception.HttpStatusCode;
            // Below 400 the provider did not refuse anything: its answer could not be understood.
            var error = status switch
            {
                HttpStatusCode.Conflict => PaymentError.AlreadyInProgress,
                HttpStatusCode.TooManyRequests or < HttpStatusCode.BadRequest or >= HttpStatusCode.InternalServerError =>
                    PaymentError.ProviderUnavailable,
                _ => PaymentError.Rejected,
            };
            var code = exception.StripeError?.Code;
            throw new PaymentException(
                error,
                $"The payment provider answered {(int)status}{(code is null ? string.Empty : $" ({code})")}.",
                code);
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or Newtonsoft.Json.JsonException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new PaymentException(PaymentError.ProviderUnavailable, "The payment provider could not be reached.");
        }
    }
}
