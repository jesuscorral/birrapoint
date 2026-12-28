using System.Net;
using BirraPoint.Api.IntegrationTests.TestHost;
using BuildingBlocks.Payments;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.PaymentAccounts.PaymentAccountApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.PaymentAccounts;

/// <summary><c>POST /me/organizer/stripe/onboarding</c> (FR-276 to FR-280, FR-288).</summary>
public sealed class ConnectPaymentAccountApiTests(ApiFactory factory) : IClassFixture<ApiFactory>, IDisposable
{
    private FaultyPaymentGateway Gateway => FaultyPaymentGateway.Of(factory);

    public void Dispose() => Gateway.Fault = null;

    [Fact]
    public async Task SendsTheOrganizerToStripeWithAnAccountOfTheAgreedKind()
    {
        var account = NewAccount();
        using var client = ClientFor(factory, account);

        using var response = await ConnectAsync(client);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.StartsWith("https://", body.GetProperty("url").GetString(), StringComparison.Ordinal);
        Assert.Equal(["url"], body.EnumerateObject().Select(p => p.Name));

        var stored = await StoredAsync(factory, account);
        Assert.NotNull(stored.AccountId);
        var request = Assert.Single(Gateway.AccountRequests, r => r.Email == account.Email);
        Assert.Equal(("ES", "full", "stripe", "stripe", true),
            (request.Country, request.Dashboard, request.FeesCollector, request.LossesCollector, request.CardPayments));
        var link = Assert.Single(Gateway.LinkRequests, l => l.ConnectedAccountId == stored.AccountId);
        Assert.Equal("http://localhost:4200/organizer/payments?stripe=return", link.ReturnUrl.AbsoluteUri);
        Assert.Equal("http://localhost:4200/organizer/payments?stripe=expired", link.RefreshUrl.AbsoluteUri);

        var (action, actor, data) = Assert.Single(await AuditAsync(factory, stored.Id));
        Assert.Equal(("StripeAccountConnected", account.Sub), (action, actor));
        Assert.DoesNotContain(stored.AccountId, data, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResumingUsesTheSameAccount()
    {
        var account = NewAccount();
        using var client = ClientFor(factory, account);
        await ConnectOkAsync(client);
        var first = await StoredAsync(factory, account);

        await ConnectOkAsync(client);

        Assert.Equal(first.AccountId, (await StoredAsync(factory, account)).AccountId);
        Assert.Single(Gateway.AccountRequests, r => r.Email == account.Email);
    }

    [Fact]
    public async Task ManyAttemptsAtOnceCreateOneAccount()
    {
        var account = NewAccount();
        using var client = ClientFor(factory, account);

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => ConnectAsync(client)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Single(Gateway.AccountRequests, r => r.Email == account.Email);
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    [Fact]
    public async Task ALostAnswerIsRetriedWithTheSameKey()
    {
        var account = NewAccount();
        using var client = ClientFor(factory, account);
        Gateway.LoseNextAccountAnswer = true;

        using (var lost = await ConnectAsync(client))
        {
            await AssertProblemAsync(lost, HttpStatusCode.ServiceUnavailable, "payments-unavailable", retryable: true);
        }

        Assert.Null((await StoredAsync(factory, account)).AccountId);
        await ConnectOkAsync(client);

        var keys = Gateway.AccountRequests.Where(r => r.Email == account.Email).Select(r => r.IdempotencyKey).ToList();
        Assert.Equal(2, keys.Count);
        Assert.NotNull(keys[0]);
        Assert.Equal(keys[0], keys[1]);
    }

    [Theory]
    [InlineData(PaymentError.ProviderUnavailable, true)]
    [InlineData(PaymentError.NotConfigured, false)]
    [InlineData(PaymentError.Rejected, false)]
    public async Task AFailureSaysWhetherRetryingHelps(PaymentError error, bool retryable)
    {
        using var client = ClientFor(factory, NewAccount());
        Gateway.Fault = error;

        using var response = await ConnectAsync(client);

        await AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, "payments-unavailable", retryable);
    }

    [Fact]
    public async Task AnUnverifiedEmailDoesNotInheritAnotherPersonsAccount()
    {
        var owner = NewAccount();
        using var ownerClient = ClientFor(factory, owner);
        await ConnectOkAsync(ownerClient);
        var before = await StoredAsync(factory, owner);

        using var intruder = ClientFor(factory, NewAccount() with { Email = owner.Email, EmailVerified = false });
        using var response = await ConnectAsync(intruder);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "email-not-verified");
        Assert.Equal("""{"connected":false,"detailsSubmitted":false,"chargesEnabled":false}""", await GetStatusAsync(intruder));
        Assert.Equal(before, await StoredAsync(factory, owner));
    }

    [Fact]
    public async Task AnUnverifiedEmailCannotConnectAnAccount()
    {
        var account = NewAccount() with { EmailVerified = false };
        using var client = ClientFor(factory, account);

        using var response = await ConnectAsync(client);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "email-not-verified");
        Assert.DoesNotContain(Gateway.AccountRequests, r => r.Email == account.Email);
    }

    [Theory]
    [InlineData("JUDGE")]
    [InlineData("BREWER")]
    public async Task OtherRolesAreRefused(string role)
    {
        using var client = ClientFor(factory, NewAccount(), role);

        using var connect = await ConnectAsync(client);
        using var refresh = await RefreshAsync(client);
        using var read = await client.GetAsync(Urls.Rel(StatusPath), TestContext.Current.CancellationToken);

        Assert.All([connect, refresh, read], r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));
    }

    [Fact]
    public async Task AnonymousCallersAreRefused()
    {
        using var client = factory.CreateClient();

        using var connect = await ConnectAsync(client);
        using var refresh = await RefreshAsync(client);
        using var read = await client.GetAsync(Urls.Rel(StatusPath), TestContext.Current.CancellationToken);

        Assert.All([connect, refresh, read], r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));
    }

    [Fact]
    public async Task ConnectingAndRefreshingShareALimitPerAccount()
    {
        using var client = ClientFor(factory, NewAccount());
        for (var i = 0; i < 10; i++)
        {
            using var allowed = i % 2 == 0 ? await ConnectAsync(client) : await RefreshAsync(client);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var connect = await ConnectAsync(client);
        using var refresh = await RefreshAsync(client);
        using var other = ClientFor(factory, NewAccount());

        await AssertProblemAsync(connect, HttpStatusCode.TooManyRequests, "rate-limited");
        await AssertProblemAsync(refresh, HttpStatusCode.TooManyRequests, "rate-limited");
        await ConnectOkAsync(other);
    }
}
