using System.Net;
using BirraPoint.Api.IntegrationTests.TestHost;
using BuildingBlocks.Payments;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.PaymentAccounts.PaymentAccountApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.PaymentAccounts;

/// <summary><c>GET /me/organizer/stripe</c> and its refresh (FR-280 to FR-282, FR-286).</summary>
public sealed class PaymentAccountStatusApiTests(ApiFactory factory) : IClassFixture<ApiFactory>, IDisposable
{
    private const string NotConnected = """{"connected":false,"detailsSubmitted":false,"chargesEnabled":false}""";

    private FaultyPaymentGateway Gateway => FaultyPaymentGateway.Of(factory);

    public void Dispose()
    {
        Gateway.Fault = null;
        Gateway.OnStatusRead = null;
    }

    [Fact]
    public async Task WithoutAnAccountEverythingIsFalse()
    {
        using var client = ClientFor(factory, NewAccount());

        Assert.Equal(NotConnected, await GetStatusAsync(client));
        using var refresh = await RefreshAsync(client);
        Assert.Equal(NotConnected[..^1] + ""","refreshed":false}""", await refresh.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReturningShowsWhatStripeSaysAtThatMoment(bool details, bool charges)
    {
        var account = NewAccount();
        using var client = ClientFor(factory, account);
        await ConnectOkAsync(client);
        Gateway.SetAccountStatus((await StoredAsync(factory, account)).AccountId!, charges, details);
        Assert.Equal("""{"connected":true,"detailsSubmitted":false,"chargesEnabled":false}""", await GetStatusAsync(client));

        using var response = await RefreshAsync(client);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var expected = $$"""{"connected":true,"detailsSubmitted":{{(details ? "true" : "false")}},"chargesEnabled":{{(charges ? "true" : "false")}}""";
        Assert.Equal(expected + ""","refreshed":true}""", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(expected + "}", await GetStatusAsync(client));
    }

    [Fact]
    public async Task WhenStripeDoesNotAnswerTheLastStatusIsShown()
    {
        using var client = ClientFor(factory, NewAccount());
        await ConnectOkAsync(client);
        using (await RefreshAsync(client))
        {
            Gateway.Fault = PaymentError.ProviderUnavailable;
        }

        using var response = await RefreshAsync(client);

        Assert.Equal(
            """{"connected":true,"detailsSubmitted":true,"chargesEnabled":true,"refreshed":false}""",
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AChangeInTheAbilityToChargeIsAuditedOnce()
    {
        var account = NewAccount();
        using var client = ClientFor(factory, account);
        await ConnectOkAsync(client);

        using var first = await RefreshAsync(client);
        using var second = await RefreshAsync(client);

        var audit = await AuditAsync(factory, (await StoredAsync(factory, account)).Id);
        Assert.Equal(["StripeAccountConnected", "StripeChargesChanged"], audit.Select(a => a.Action));
        Assert.Equal(account.Sub, audit[1].Actor);
    }

    [Fact]
    public async Task ASlowOldAnswerNeverReplacesANewerOne()
    {
        var account = NewAccount();
        using var client = ClientFor(factory, account);
        await ConnectOkAsync(client);
        var accountId = (await StoredAsync(factory, account)).AccountId!;
        var read = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Gateway.OnStatusRead = () =>
        {
            Gateway.OnStatusRead = null;
            read.SetResult();
            return release.Task;
        };

#pragma warning disable CA2025 // Both are awaited below, before the client is disposed.
        // The first refresh has read "can charge" and is held; meanwhile Stripe disables the account.
        var slow = RefreshAsync(client);
        await read.Task.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        Gateway.SetAccountStatus(accountId, chargesEnabled: false, detailsSubmitted: true);
        var fast = RefreshAsync(client);
#pragma warning restore CA2025
        await Task.WhenAny(fast, Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));
        release.SetResult();
        using var first = await slow;
        using var second = await fast;

        Assert.False((await StoredAsync(factory, account)).ChargesEnabled);
    }
}
