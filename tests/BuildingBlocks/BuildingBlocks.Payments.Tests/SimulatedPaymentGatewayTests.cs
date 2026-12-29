namespace BuildingBlocks.Payments.Tests;

/// <summary>The simulated provider answers predictably and goes through the real signature check (FR-210).</summary>
public sealed class SimulatedPaymentGatewayTests
{
    private readonly SimulatedPaymentGateway gateway = new(SimulatedPaymentGateway.DefaultWebhookSecret, TimeProvider.System);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private async Task<string> ReadyAccountAsync()
    {
        var account = await gateway.CreateConnectedAccountAsync(new ConnectedAccountRequest("ES"), Token);
        await gateway.CreateOnboardingLinkAsync(
            new OnboardingLinkRequest(account.Id, new Uri("https://a.example/r"), new Uri("https://a.example/b")), Token);
        return account.Id;
    }

    private PaymentNotification Read(SignedNotification signed) => gateway.ReadWebhook(signed.Payload, signed.SignatureHeader);

    [Fact]
    public async Task AnAccountCanChargeOnceItsOnboardingWasStarted()
    {
        var account = await gateway.CreateConnectedAccountAsync(new ConnectedAccountRequest(), Token);
        Assert.Equal("acct_sim_1", account.Id);
        Assert.False((await gateway.GetAccountStatusAsync(account.Id, Token)).ChargesEnabled);

        var link = await gateway.CreateOnboardingLinkAsync(
            new OnboardingLinkRequest(account.Id, new Uri("https://a.example/r"), new Uri("https://a.example/b")), Token);

        Assert.True(link.ExpiresAt > DateTimeOffset.UtcNow);
        Assert.True((await gateway.GetAccountStatusAsync(account.Id, Token)).ChargesEnabled);
        var notification = Read(gateway.NotifyAccountUpdated(account.Id));
        Assert.Equal(PaymentNotificationType.AccountUpdated, notification.Type);
        Assert.True(notification.Account!.ChargesEnabled);
    }

    [Fact]
    public async Task TheSameKeyGivesTheSameAccountAlsoAfterARestart()
    {
        var request = new ConnectedAccountRequest("ES", IdempotencyKey: "organizer-1");

        var first = await gateway.CreateConnectedAccountAsync(request, Token);
        var again = await gateway.CreateConnectedAccountAsync(request, Token);
        var other = await gateway.CreateConnectedAccountAsync(request with { IdempotencyKey = "organizer-2" }, Token);
        var restarted = new SimulatedPaymentGateway(SimulatedPaymentGateway.DefaultWebhookSecret, TimeProvider.System);

        Assert.Equal(first, again);
        Assert.NotEqual(first, other);
        Assert.Equal(new ConnectedAccountStatus(first.Id, false, false), await restarted.GetAccountStatusAsync(first.Id, Token));
        Assert.Equal(first, await restarted.CreateConnectedAccountAsync(request, Token));
    }

    [Fact]
    public async Task AnAccountCanBeGivenAStatus()
    {
        var account = await ReadyAccountAsync();

        gateway.SetAccountStatus(account, chargesEnabled: false, detailsSubmitted: true);

        Assert.Equal(new ConnectedAccountStatus(account, false, true), await gateway.GetAccountStatusAsync(account, Token));
        Assert.Equal(new ConnectedAccountStatus(account, false, true), Read(gateway.NotifyAccountUpdated(account)).Account);
    }

    // The database of a local stack outlives the provider, and a page id is unique there.
    [Fact]
    public async Task APageOpenedAfterARestartDoesNotRepeatAnEarlierId()
    {
        var request = TestData.Checkout(await ReadyAccountAsync());
        var before = await gateway.CreateCheckoutAsync(request, Token);
        var restarted = new SimulatedPaymentGateway(SimulatedPaymentGateway.DefaultWebhookSecret, TimeProvider.System);
        var account = await restarted.CreateConnectedAccountAsync(new ConnectedAccountRequest("ES"), Token);
        restarted.SetAccountStatus(account.Id, chargesEnabled: true, detailsSubmitted: true);

        var after = await restarted.CreateCheckoutAsync(
            request with { ConnectedAccountId = account.Id, IdempotencyKey = "payment-2" }, Token);

        Assert.NotEqual(before.Id, after.Id);
    }

    [Fact]
    public async Task TheSameKeyGivesTheSamePage()
    {
        var request = TestData.Checkout(await ReadyAccountAsync());

        var first = await gateway.CreateCheckoutAsync(request, Token);
        var again = await gateway.CreateCheckoutAsync(request, Token);
        var other = await gateway.CreateCheckoutAsync(request with { IdempotencyKey = "payment-2" }, Token);

        Assert.StartsWith("cs_sim_", first.Id, StringComparison.Ordinal);
        Assert.Equal(first, again);
        Assert.NotEqual(first.Id, other.Id);
    }

    [Fact]
    public async Task TheSameKeyWithAnotherRequestIsRejected()
    {
        var request = TestData.Checkout(await ReadyAccountAsync());
        await gateway.CreateCheckoutAsync(request, Token);

        var exception = await Assert.ThrowsAsync<PaymentException>(
            () => gateway.CreateCheckoutAsync(request with { Quantity = 3 }, Token));

        Assert.Equal(PaymentError.Rejected, exception.Error);
    }

    [Theory]
    [InlineData(29)]
    [InlineData((24 * 60) + 1)]
    public async Task AnExpiryOutsideTheProvidersRangeIsRejected(int minutes)
    {
        var request = TestData.Checkout(await ReadyAccountAsync(), expiresAt: DateTimeOffset.UtcNow.AddMinutes(minutes));

        var exception = await Assert.ThrowsAsync<PaymentException>(() => gateway.CreateCheckoutAsync(request, Token));

        Assert.Equal(PaymentError.Rejected, exception.Error);
    }

    [Fact]
    public async Task AnAccountThatCannotChargeGetsNoPage()
    {
        var account = await gateway.CreateConnectedAccountAsync(new ConnectedAccountRequest(), Token);

        await Assert.ThrowsAsync<PaymentException>(() => gateway.CreateCheckoutAsync(TestData.Checkout(account.Id), Token));
        await Assert.ThrowsAsync<PaymentException>(() => gateway.GetAccountStatusAsync("acct_unknown", Token));
    }

    [Fact]
    public async Task APaidPageIsNotifiedWithItsTotalAndCanNoLongerBeExpired()
    {
        var account = await ReadyAccountAsync();
        var session = await gateway.CreateCheckoutAsync(TestData.Checkout(account), Token);

        var notification = Read(gateway.NotifyCheckoutCompleted(session.Id));

        Assert.Equal(PaymentNotificationType.CheckoutCompleted, notification.Type);
        Assert.Equal(account, notification.ConnectedAccountId);
        Assert.Equal(session.Id, notification.Checkout!.CheckoutId);
        Assert.True(notification.Checkout.IsPaid);
        Assert.Equal(2500, notification.Checkout.AmountTotalCents);
        Assert.Equal("eur", notification.Checkout.Currency);
        Assert.StartsWith("pi_sim_", notification.Checkout.PaymentIntentId, StringComparison.Ordinal);
        Assert.Equal("42", notification.Checkout.Metadata["payment"]);
        await Assert.ThrowsAsync<PaymentException>(() => gateway.ExpireCheckoutAsync(account, session.Id, Token));
    }

    [Fact]
    public async Task AnExpiredPageIsNotified()
    {
        var account = await ReadyAccountAsync();
        var session = await gateway.CreateCheckoutAsync(TestData.Checkout(account), Token);

        await gateway.ExpireCheckoutAsync(account, session.Id, Token);
        var notification = Read(gateway.NotifyCheckoutExpired(session.Id));

        Assert.Equal(PaymentNotificationType.CheckoutExpired, notification.Type);
        Assert.False(notification.Checkout!.IsPaid);
        Assert.Null(notification.Checkout.PaymentIntentId);
    }

    /// <summary>The database outlives the process and ignores an event it has seen before.</summary>
    [Fact]
    public async Task ARestartedGatewayNeverRepeatsTheIdOfANotification()
    {
        var account = await ReadyAccountAsync();
        var restarted = new SimulatedPaymentGateway(SimulatedPaymentGateway.DefaultWebhookSecret, TimeProvider.System);
        await restarted.GetAccountStatusAsync(account, Token);

        Assert.NotEqual(Read(gateway.NotifyAccountUpdated(account)).Id, Read(restarted.NotifyAccountUpdated(account)).Id);
    }

    [Fact]
    public async Task ThePageTellsWhetherItIsOpenPaidOrExpired()
    {
        var account = await ReadyAccountAsync();
        var paid = await gateway.CreateCheckoutAsync(TestData.Checkout(account), Token);
        var expired = await gateway.CreateCheckoutAsync(TestData.Checkout(account) with { IdempotencyKey = "another" }, Token);

        Assert.Equal(CheckoutState.Open, await gateway.GetCheckoutStateAsync(account, paid.Id, Token));
        gateway.NotifyCheckoutCompleted(paid.Id);
        await gateway.ExpireCheckoutAsync(account, expired.Id, Token);

        Assert.Equal(CheckoutState.Paid, await gateway.GetCheckoutStateAsync(account, paid.Id, Token));
        Assert.Equal(CheckoutState.Expired, await gateway.GetCheckoutStateAsync(account, expired.Id, Token));
        await Assert.ThrowsAsync<PaymentException>(async () => await gateway.GetCheckoutStateAsync(await ReadyAccountAsync(), paid.Id, Token));
    }

    [Fact]
    public async Task APageIsOnlyExpiredThroughItsOwnAccount()
    {
        var session = await gateway.CreateCheckoutAsync(TestData.Checkout(await ReadyAccountAsync()), Token);
        var other = await ReadyAccountAsync();

        await Assert.ThrowsAsync<PaymentException>(() => gateway.ExpireCheckoutAsync(other, session.Id, Token));
    }
}
