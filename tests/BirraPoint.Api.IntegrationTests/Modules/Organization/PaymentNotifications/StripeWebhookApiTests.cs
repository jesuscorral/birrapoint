using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.TestHost;
using BuildingBlocks.Payments;
using Microsoft.EntityFrameworkCore;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.PaymentAccounts.PaymentAccountApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.PaymentNotifications;

/// <summary><c>POST /webhooks/stripe</c> (FR-283 to FR-286, SC-097).</summary>
public sealed class StripeWebhookApiTests(ApiFactory factory) : IClassFixture<ApiFactory>, IDisposable
{
    private const string Secret = "whsec_simulated";

    private readonly HttpClient _stripe = factory.CreateClient();

    private FaultyPaymentGateway Gateway => FaultyPaymentGateway.Of(factory);

    public void Dispose()
    {
        Gateway.Fault = null;
        _stripe.Dispose();
    }

    [Fact]
    public async Task AGenuineNotificationUpdatesTheStatusWithoutTheOrganizer()
    {
        var (account, accountId) = await ConnectedAsync();
        var signed = Gateway.NotifyAccountUpdated(accountId);

        using var response = await SendAsync(signed.Payload.ToArray(), signed.SignatureHeader);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var stored = await StoredAsync(factory, account);
        Assert.True(stored is { ChargesEnabled: true, DetailsSubmitted: true });
        var change = Assert.Single(await AuditAsync(factory, stored.Id), a => a.Action == "StripeChargesChanged");
        Assert.Equal("stripe-webhook", change.Actor);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("wrong")]
    [InlineData("old")]
    [InlineData("changed body")]
    public async Task AForgedNotificationIsRefusedAndChangesNothing(string forgery)
    {
        var (account, accountId) = await ConnectedAsync();
        var id = NewEventId();
        var body = AccountUpdated(id, accountId, accountId);
        var signature = forgery switch
        {
            "missing" => null,
            "wrong" => Sign(body, "whsec_other"),
            "old" => Sign(body, Secret, DateTimeOffset.UtcNow.AddMinutes(-6)),
            _ => Sign(body, Secret),
        };

        using var response = await SendAsync(
            Encoding.UTF8.GetBytes(forgery == "changed body" ? body.Replace("true", "false", StringComparison.Ordinal) : body), signature);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "invalid-webhook-signature");
        Assert.False((await StoredAsync(factory, account)).ChargesEnabled);
        Assert.Equal(0, await EventsAsync(id));
    }

    [Fact]
    public async Task TheLogsHoldNeitherTheSignatureNorTheBodyNorTheSecret()
    {
        var (_, accountId) = await ConnectedAsync();
        var id = NewEventId();
        var body = AccountUpdated(id, accountId, accountId);
        var genuine = Sign(body, Secret);
        var forged = Sign(body, "whsec_other");
        using var logs = CapturedLogs.Of(factory);

        using (await SendAsync(Encoding.UTF8.GetBytes(body), forged))
        using (await SendAsync(Encoding.UTF8.GetBytes(body), genuine))
        {
            Assert.Contains("StripeWebhookEvents", logs.Text, StringComparison.Ordinal);
            Assert.All(
                [genuine, forged, Secret, id, accountId, body],
                sensitive => Assert.DoesNotContain(sensitive, logs.Text, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task ARepeatedNotificationHasNoSecondEffect()
    {
        var (account, accountId) = await ConnectedAsync();
        var signed = Gateway.NotifyAccountUpdated(accountId);
        using (await SendAsync(signed.Payload.ToArray(), signed.SignatureHeader))
        {
            Gateway.SetAccountStatus(accountId, chargesEnabled: false, detailsSubmitted: true);
        }

        using var again = await SendAsync(signed.Payload.ToArray(), signed.SignatureHeader);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.True((await StoredAsync(factory, account)).ChargesEnabled);
    }

    [Fact]
    public async Task TheSameNotificationManyTimesAtOnceTakesEffectOnce()
    {
        var (account, accountId) = await ConnectedAsync();
        var id = NewEventId();
        var body = AccountUpdated(id, accountId, accountId);

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => SendAsync(Encoding.UTF8.GetBytes(body), Sign(body, Secret))));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, await EventsAsync(id));
        Assert.Single(await AuditAsync(factory, (await StoredAsync(factory, account)).Id), a => a.Action == "StripeChargesChanged");
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    [Fact]
    public async Task TheStoredStatusIsTheCurrentOneWhateverTheOrderOfTheNotifications()
    {
        var (account, accountId) = await ConnectedAsync();
        var enabled = Gateway.NotifyAccountUpdated(accountId);
        Gateway.SetAccountStatus(accountId, chargesEnabled: false, detailsSubmitted: true);
        var disabled = Gateway.NotifyAccountUpdated(accountId);

        using var newer = await SendAsync(disabled.Payload.ToArray(), disabled.SignatureHeader);
        using var older = await SendAsync(enabled.Payload.ToArray(), enabled.SignatureHeader);

        Assert.Equal(HttpStatusCode.OK, older.StatusCode);
        Assert.False((await StoredAsync(factory, account)).ChargesEnabled);
    }

    [Theory]
    [InlineData("unknown type")]
    [InlineData("unknown account")]
    [InlineData("other origin")]
    [InlineData("no origin")]
    public async Task AGenuineNotificationThatIsNotForAnOrganizerIsAcceptedWithoutEffects(string kind)
    {
        var (account, accountId) = await ConnectedAsync();
        var (_, other) = await ConnectedAsync();
        var id = NewEventId();
        var body = kind switch
        {
            "unknown type" => AccountUpdated(id, accountId, accountId, "payout.paid"),
            "unknown account" => AccountUpdated(id, "acct_nobody", "acct_nobody"),
            "other origin" => AccountUpdated(id, other, accountId),
            _ => AccountUpdated(id, null, accountId),
        };

        using var response = await SendAsync(Encoding.UTF8.GetBytes(body), Sign(body, Secret));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await StoredAsync(factory, account)).ChargesEnabled);
        Assert.Equal(0, await EventsAsync(id));
    }

    [Fact]
    public async Task AFailureHalfwayStoresNothingAndTheNextDeliveryCounts()
    {
        var (account, accountId) = await ConnectedAsync();
        var id = NewEventId();
        var body = AccountUpdated(id, accountId, accountId);
        Gateway.Fault = PaymentError.ProviderUnavailable;

        using (var failed = await SendAsync(Encoding.UTF8.GetBytes(body), Sign(body, Secret)))
        {
            await AssertProblemAsync(failed, HttpStatusCode.ServiceUnavailable, "payments-unavailable");
        }

        Assert.Equal(0, await EventsAsync(id));
        Gateway.Fault = null;
        using var delivered = await SendAsync(Encoding.UTF8.GetBytes(body), Sign(body, Secret));

        Assert.Equal(HttpStatusCode.OK, delivered.StatusCode);
        Assert.Equal(1, await EventsAsync(id));
        Assert.True((await StoredAsync(factory, account)).ChargesEnabled);
    }

    [Fact]
    public async Task ABodyThatIsTooLargeIsRefusedBeforeReadingIt()
    {
        using var response = await SendAsync(new byte[(256 * 1024) + 1], "t=1,v1=00");

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    private static string NewEventId() => $"evt_{Guid.NewGuid():N}";

    private static string AccountUpdated(string id, string? origin, string accountId, string type = "account.updated") =>
        JsonSerializer.Serialize(new
        {
            id,
            type,
            account = origin,
            data = new { @object = new { id = accountId, charges_enabled = true, details_submitted = true } },
        });

    internal static string Sign(string body, string secret, DateTimeOffset? at = null)
    {
        var timestamp = (at ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        var hash = System.Security.Cryptography.HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{timestamp}.{body}")));
        return string.Create(CultureInfo.InvariantCulture, $"t={timestamp},v1={Convert.ToHexStringLower(hash)}");
    }

    /// <summary>An organizer who finished in Stripe, before BirraPoint knows it.</summary>
    private async Task<(Account Account, string AccountId)> ConnectedAsync()
    {
        var account = NewAccount();
        using var client = ClientFor(factory, account);
        await ConnectOkAsync(client);
        return (account, (await StoredAsync(factory, account)).AccountId!);
    }

    private async Task<HttpResponseMessage> SendAsync(byte[] body, string? signature)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Urls.Rel("/api/v1/webhooks/stripe")) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new("application/json");
        if (signature is not null)
        {
            request.Headers.TryAddWithoutValidation("Stripe-Signature", signature);
        }

        return await _stripe.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private async Task<int> EventsAsync(string id)
    {
        await using var db = TestDb.Connect(factory.ConnectionString);
        return await db.Organization.StripeWebhookEvents.CountAsync(e => e.EventId == id, TestContext.Current.CancellationToken);
    }
}
