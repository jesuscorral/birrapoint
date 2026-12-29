using System.Text;
using Stripe;

#pragma warning disable CA2000 // The gateway owns and disposes its HttpClient.

namespace BuildingBlocks.Payments.Tests;

/// <summary>A notification is read only once its signature holds over the bytes received (FR-208).</summary>
public sealed class WebhookTests : IDisposable
{
    private const string Completed =
        """{"id":"evt_1","object":"event","api_version":"2019-01-01","type":"checkout.session.completed","account":"acct_1","data":{"object":{"id":"cs_1","object":"checkout.session","payment_status":"paid","amount_total":2500,"currency":"eur","payment_intent":"pi_1","metadata":{"payment":"42","note":"café"}}}}""";

    private readonly StripePaymentGateway gateway = new(
        TestData.SecretKey, TestData.WebhookSecret, new HttpClient(), TimeProvider.System);

    public void Dispose() => gateway.Dispose();

    private static string Sign(string payload, string secret = TestData.WebhookSecret, TimeSpan? age = null) =>
        EventUtility.GenerateSignatureHeader(
            payload, secret, DateTimeOffset.UtcNow.Subtract(age ?? TimeSpan.Zero).ToUnixTimeSeconds());

    private PaymentNotification Read(string payload, string? signature) =>
        gateway.ReadWebhook(Encoding.UTF8.GetBytes(payload), signature);

    private void AssertRefused(string payload, string? signature)
    {
        var exception = Assert.Throws<PaymentException>(() => Read(payload, signature));

        Assert.Equal(PaymentError.InvalidNotification, exception.Error);
        var text = exception.ToString();
        Assert.DoesNotContain(TestData.WebhookSecret, text, StringComparison.Ordinal);
        Assert.DoesNotContain("cs_1", text, StringComparison.Ordinal);
        if (!string.IsNullOrEmpty(signature))
        {
            Assert.DoesNotContain(signature, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ReadsACompletedPaymentFromAnotherApiVersion()
    {
        var notification = Read(Completed, Sign(Completed));

        Assert.Equal("evt_1", notification.Id);
        Assert.Equal(PaymentNotificationType.CheckoutCompleted, notification.Type);
        Assert.Equal("acct_1", notification.ConnectedAccountId);
        var checkout = Assert.IsType<CheckoutNotification>(notification.Checkout);
        Assert.Equal("cs_1", checkout.CheckoutId);
        Assert.True(checkout.IsPaid);
        Assert.Equal(2500, checkout.AmountTotalCents);
        Assert.Equal("eur", checkout.Currency);
        Assert.Equal("pi_1", checkout.PaymentIntentId);
        Assert.Equal("café", checkout.Metadata["note"]);
    }

    [Fact]
    public void ReadsAnExpiredPage()
    {
        const string payload =
            """{"id":"evt_2","type":"checkout.session.expired","account":"acct_1","data":{"object":{"id":"cs_1","payment_status":"unpaid","metadata":{}}}}""";

        var notification = Read(payload, Sign(payload));

        Assert.Equal(PaymentNotificationType.CheckoutExpired, notification.Type);
        Assert.False(notification.Checkout!.IsPaid);
    }

    [Fact]
    public void ReadsAnAccountUpdate()
    {
        const string payload =
            """{"id":"evt_3","type":"account.updated","account":"acct_1","data":{"object":{"id":"acct_1","charges_enabled":true,"details_submitted":false}}}""";

        var notification = Read(payload, Sign(payload));

        Assert.Equal(PaymentNotificationType.AccountUpdated, notification.Type);
        Assert.Equal(new ConnectedAccountStatus("acct_1", ChargesEnabled: true, DetailsSubmitted: false), notification.Account);
    }

    [Fact]
    public void ReturnsAnUnknownTypeAsUnknown()
    {
        const string payload = """{"id":"evt_4","type":"invoice.paid","data":{"object":{"id":"in_1"}}}""";

        var notification = Read(payload, Sign(payload));

        Assert.Equal(PaymentNotificationType.Unknown, notification.Type);
        Assert.Equal("invoice.paid", notification.ProviderType);
        Assert.Null(notification.Checkout);
    }

    [Fact]
    public void RefusesAWrongSignature() => AssertRefused(Completed, Sign(Completed, "whsec_other"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nonsense")]
    public void RefusesAMissingOrMalformedSignature(string? signature) => AssertRefused(Completed, signature);

    [Fact]
    public void RefusesAnOldSignature() => AssertRefused(Completed, Sign(Completed, age: TimeSpan.FromMinutes(6)));

    [Fact]
    public void RefusesAnAlteredBody() =>
        AssertRefused(Completed.Replace("2500", "1", StringComparison.Ordinal), Sign(Completed));

    [Fact]
    public void RefusesASignedBodyThatIsNotANotification()
    {
        AssertRefused("not json cs_1", Sign("not json cs_1"));
        AssertRefused("""{"id":"cs_1"}""", Sign("""{"id":"cs_1"}"""));
    }
}
