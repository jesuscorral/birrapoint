using System.Globalization;
using System.Net;
using System.Text.Json;

#pragma warning disable CA2000 // The gateway owns and disposes its HttpClient.

namespace BuildingBlocks.Payments.Tests;

/// <summary>What the Stripe gateway sends and how it reports failures (FR-206, FR-207), with no network.</summary>
public sealed class StripePaymentGatewayTests
{
    private const string SessionJson =
        """{"id":"cs_test_1","object":"checkout.session","url":"https://checkout.stripe.com/c/pay/cs_test_1","expires_at":1893456000}""";

    private static StripePaymentGateway Gateway(StubHttpHandler handler, TimeSpan? timeout = null) => new(
        TestData.SecretKey, TestData.WebhookSecret,
        new HttpClient(handler) { Timeout = timeout ?? TimeSpan.FromSeconds(5) }, TimeProvider.System);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CreatesAConnectedAccountThatTakesCardsWithTheRequestedConditions()
    {
        using var handler = StubHttpHandler.Json("""{"id":"acct_1","object":"v2.core.account"}""");
        using var gateway = Gateway(handler);

        var account = await gateway.CreateConnectedAccountAsync(
            new ConnectedAccountRequest("ES", "club@example.com", "full", "stripe", "stripe", CardPayments: true, IdempotencyKey: "organizer-1"), Token);

        Assert.Equal("acct_1", account.Id);
        var sent = Assert.Single(handler.Sent);
        Assert.Equal("POST /v2/core/accounts", $"{sent.Method} {sent.Path}");
        Assert.Equal("organizer-1", sent.Headers["Idempotency-Key"]);
        using var body = JsonDocument.Parse(sent.Body);
        var root = body.RootElement;
        Assert.Equal("es", root.GetProperty("identity").GetProperty("country").GetString());
        Assert.Equal("club@example.com", root.GetProperty("contact_email").GetString());
        Assert.Equal("full", root.GetProperty("dashboard").GetString());
        var responsibilities = root.GetProperty("defaults").GetProperty("responsibilities");
        Assert.Equal("stripe", responsibilities.GetProperty("fees_collector").GetString());
        Assert.Equal("stripe", responsibilities.GetProperty("losses_collector").GetString());
        Assert.True(root.GetProperty("configuration").GetProperty("merchant").GetProperty("capabilities")
            .GetProperty("card_payments").GetProperty("requested").GetBoolean());
    }

    [Fact]
    public async Task SendsNothingTheCallerDidNotAskForWhenCreatingAnAccount()
    {
        using var handler = StubHttpHandler.Json("""{"id":"acct_1","object":"v2.core.account"}""");
        using var gateway = Gateway(handler);

        await gateway.CreateConnectedAccountAsync(new ConnectedAccountRequest(), Token);

        using var body = JsonDocument.Parse(Assert.Single(handler.Sent).Body);
        Assert.Empty(body.RootElement.EnumerateObject());
    }

    [Fact]
    public async Task CreatesAnOnboardingLink()
    {
        using var handler = StubHttpHandler.Json(
            """{"object":"account_link","url":"https://connect.stripe.com/setup/s/abc","expires_at":1893456000}""");
        using var gateway = Gateway(handler);

        var link = await gateway.CreateOnboardingLinkAsync(
            new OnboardingLinkRequest("acct_1", new Uri("https://app.example/refresh"), new Uri("https://app.example/return")), Token);

        Assert.Equal(new Uri("https://connect.stripe.com/setup/s/abc"), link.Url);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1893456000), link.ExpiresAt);
        var sent = Assert.Single(handler.Sent);
        Assert.Equal("/v1/account_links", sent.Path);
        Assert.Equal("acct_1", sent.Form["account"]);
        Assert.Equal("account_onboarding", sent.Form["type"]);
        Assert.Equal("https://app.example/refresh", sent.Form["refresh_url"]);
        Assert.Equal("https://app.example/return", sent.Form["return_url"]);
    }

    [Fact]
    public async Task ReadsWhetherTheAccountCanCharge()
    {
        using var handler = StubHttpHandler.Json("""{"id":"acct_1","object":"account","charges_enabled":true,"details_submitted":true}""");
        using var gateway = Gateway(handler);

        var status = await gateway.GetAccountStatusAsync("acct_1", Token);

        Assert.Equal(new ConnectedAccountStatus("acct_1", ChargesEnabled: true, DetailsSubmitted: true), status);
        Assert.Equal("GET /v1/accounts/acct_1", $"{handler.Sent[0].Method} {handler.Sent[0].Path}");
    }

    [Fact]
    public async Task CreatesAPaymentPageAsADirectChargeToTheConnectedAccount()
    {
        using var handler = StubHttpHandler.Json(SessionJson);
        using var gateway = Gateway(handler);
        var request = TestData.Checkout() with { ApplicationFeeCents = 100 };

        var session = await gateway.CreateCheckoutAsync(request, Token);

        Assert.Equal("cs_test_1", session.Id);
        Assert.Equal(new Uri("https://checkout.stripe.com/c/pay/cs_test_1"), session.Url);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1893456000), session.ExpiresAt);
        var sent = Assert.Single(handler.Sent);
        Assert.Equal("POST /v1/checkout/sessions", $"{sent.Method} {sent.Path}");
        Assert.Equal("acct_1", sent.Headers["Stripe-Account"]);
        Assert.Equal("payment-1", sent.Headers["Idempotency-Key"]);
        Assert.Equal("payment", sent.Form["mode"]);
        // Cards only: a delayed method would confirm through a notification that is not read.
        Assert.Equal("card", sent.Form["allowed_payment_method_types[0]"]);
        Assert.DoesNotContain("allowed_payment_method_types[1]", sent.Form.Keys);
        Assert.Equal("1250", sent.Form["line_items[0][price_data][unit_amount]"]);
        Assert.Equal("eur", sent.Form["line_items[0][price_data][currency]"]);
        Assert.Equal("Two entries", sent.Form["line_items[0][price_data][product_data][name]"]);
        Assert.Equal("2", sent.Form["line_items[0][quantity]"]);
        Assert.Equal("42", sent.Form["metadata[payment]"]);
        Assert.Equal(request.ExpiresAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), sent.Form["expires_at"]);
        Assert.Equal("100", sent.Form["payment_intent_data[application_fee_amount]"]);
        Assert.Equal("https://app.example/paid", sent.Form["success_url"]);
        Assert.Equal("https://app.example/cancelled", sent.Form["cancel_url"]);
    }

    [Fact]
    public async Task WithoutAFeeNoneIsSent()
    {
        using var handler = StubHttpHandler.Json(SessionJson);
        using var gateway = Gateway(handler);

        await gateway.CreateCheckoutAsync(TestData.Checkout(), Token);

        Assert.DoesNotContain(handler.Sent[0].Form.Keys, key => key.StartsWith("payment_intent_data", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(100, 0)]
    public async Task APaymentWithoutAPositiveAmountAndQuantityIsNotSent(long amount, int quantity)
    {
        using var handler = StubHttpHandler.Json(SessionJson);
        using var gateway = Gateway(handler);

        await Assert.ThrowsAnyAsync<ArgumentException>(() => gateway.CreateCheckoutAsync(
            TestData.Checkout() with { AmountPerUnitCents = amount, Quantity = quantity }, Token));
        Assert.Empty(handler.Sent);
    }

    [Fact]
    public async Task ExpiresAPaymentPageOnItsAccount()
    {
        using var handler = StubHttpHandler.Json(SessionJson);
        using var gateway = Gateway(handler);

        await gateway.ExpireCheckoutAsync("acct_1", "cs_test_1", Token);

        var sent = Assert.Single(handler.Sent);
        Assert.Equal("POST /v1/checkout/sessions/cs_test_1/expire", $"{sent.Method} {sent.Path}");
        Assert.Equal("acct_1", sent.Headers["Stripe-Account"]);
    }

    [Theory]
    [InlineData("open", CheckoutState.Open)]
    [InlineData("complete", CheckoutState.Paid)]
    [InlineData("expired", CheckoutState.Expired)]
    public async Task ReadsTheStateOfAPaymentPageOnItsAccount(string status, CheckoutState expected)
    {
        using var handler = StubHttpHandler.Json($$"""{"id":"cs_test_1","object":"checkout.session","status":"{{status}}"}""");
        using var gateway = Gateway(handler);

        Assert.Equal(expected, await gateway.GetCheckoutStateAsync("acct_1", "cs_test_1", Token));

        var sent = Assert.Single(handler.Sent);
        Assert.Equal("GET /v1/checkout/sessions/cs_test_1", $"{sent.Method} {sent.Path}");
        Assert.Equal("acct_1", sent.Headers["Stripe-Account"]);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task ARefusedRequestIsReportedAsRejectedWithoutTheProvidersMessage(HttpStatusCode status)
    {
        using var handler = StubHttpHandler.Json(
            """{"error":{"type":"invalid_request_error","code":"parameter_invalid","message":"Invalid API Key provided: sk_test_unit_tests_secret"}}""",
            status);
        using var gateway = Gateway(handler);

        var exception = await Assert.ThrowsAsync<PaymentException>(() => gateway.CreateCheckoutAsync(TestData.Checkout(), Token));

        Assert.Equal(PaymentError.Rejected, exception.Error);
        Assert.Equal("parameter_invalid", exception.ProviderCode);
        Assert.DoesNotContain(TestData.SecretKey, exception.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, """{"error":{"type":"api_error","message":"boom"}}""")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":{"type":"invalid_request_error","code":"rate_limit"}}""")]
    [InlineData(HttpStatusCode.BadGateway, "<html>bad gateway</html>")]
    public async Task AProviderFaultIsReportedAsUnavailable(HttpStatusCode status, string body)
    {
        using var handler = StubHttpHandler.Json(body, status);
        using var gateway = Gateway(handler);

        var exception = await Assert.ThrowsAsync<PaymentException>(() => gateway.GetAccountStatusAsync("acct_1", Token));

        Assert.Equal(PaymentError.ProviderUnavailable, exception.Error);
    }

    [Fact]
    public async Task ARequestStillBeingAnsweredIsToldApart()
    {
        using var handler = StubHttpHandler.Json(
            """{"error":{"type":"idempotency_error","code":"idempotency_key_in_use"}}""", HttpStatusCode.Conflict);
        using var gateway = Gateway(handler);

        var exception = await Assert.ThrowsAsync<PaymentException>(() => gateway.CreateCheckoutAsync(TestData.Checkout(), Token));

        Assert.Equal(PaymentError.AlreadyInProgress, exception.Error);
    }

    [Fact]
    public async Task ANetworkFailureIsReportedAsUnavailableAfterTwoRetriesWithTheSameKey()
    {
        using var handler = new StubHttpHandler((_, _) => throw new HttpRequestException("no route"));
        using var gateway = Gateway(handler);

        var exception = await Assert.ThrowsAsync<PaymentException>(() => gateway.CreateCheckoutAsync(TestData.Checkout(), Token));

        Assert.Equal(PaymentError.ProviderUnavailable, exception.Error);
        Assert.Equal(3, handler.Sent.Count);
        Assert.All(handler.Sent, sent => Assert.Equal("payment-1", sent.Headers["Idempotency-Key"]));
    }

    [Fact]
    public async Task ASlowProviderTimesOutAsUnavailable()
    {
        using var handler = new StubHttpHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage();
        });
        using var gateway = Gateway(handler, TimeSpan.FromMilliseconds(100));

        var exception = await Assert.ThrowsAsync<PaymentException>(() => gateway.GetAccountStatusAsync("acct_1", Token));

        Assert.Equal(PaymentError.ProviderUnavailable, exception.Error);
    }

    [Fact]
    public async Task ACallersCancellationStaysACancellation()
    {
        using var handler = StubHttpHandler.Json(SessionJson);
        using var gateway = Gateway(handler);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gateway.GetAccountStatusAsync("acct_1", cancelled.Token));
    }
}
