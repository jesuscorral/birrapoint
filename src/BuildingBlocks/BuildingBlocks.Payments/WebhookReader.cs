using System.Text;
using System.Text.Json;
using Stripe;

namespace BuildingBlocks.Payments;

/// <summary>
/// Verifies and reads a notification, whatever API version the provider's account is on: only the few fields used here
/// are read, straight from the verified text.
/// </summary>
internal static class WebhookReader
{
    private const long ToleranceSeconds = 300;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static PaymentNotification Read(ReadOnlyMemory<byte> payload, string? signatureHeader, string secret, TimeProvider time)
    {
        var json = Verify(payload, signatureHeader, secret, time);
        try
        {
            using var document = JsonDocument.Parse(json);
            return Parse(document.RootElement);
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw Refused("The notification could not be read.");
        }
    }

    private static string Verify(ReadOnlyMemory<byte> payload, string? signatureHeader, string secret, TimeProvider time)
    {
        if (string.IsNullOrWhiteSpace(signatureHeader))
        {
            throw Refused("The notification has no signature.");
        }

        try
        {
            var json = StrictUtf8.GetString(payload.Span);
            EventUtility.ValidateSignature(json, signatureHeader, secret, ToleranceSeconds, time.GetUtcNow().ToUnixTimeSeconds());
            return json;
        }
        catch (Exception exception) when (exception is StripeException or ArgumentException or FormatException or OverflowException)
        {
            throw Refused("The notification signature is not valid.");
        }
    }

    private static PaymentException Refused(string message) => new(PaymentError.InvalidNotification, message);

    private static PaymentNotification Parse(JsonElement root)
    {
        var id = Required(root, "id");
        var providerType = Required(root, "type");
        var account = Optional(root, "account");
        var type = providerType switch
        {
            "checkout.session.completed" => PaymentNotificationType.CheckoutCompleted,
            "checkout.session.expired" => PaymentNotificationType.CheckoutExpired,
            "account.updated" => PaymentNotificationType.AccountUpdated,
            _ => PaymentNotificationType.Unknown,
        };
        if (type == PaymentNotificationType.Unknown)
        {
            return new PaymentNotification(id, type, providerType, account);
        }

        var data = root.GetProperty("data").GetProperty("object");
        if (type == PaymentNotificationType.AccountUpdated)
        {
            var status = new ConnectedAccountStatus(
                Required(data, "id"), data.GetProperty("charges_enabled").GetBoolean(), data.GetProperty("details_submitted").GetBoolean());
            return new PaymentNotification(id, type, providerType, account, Account: status);
        }

        var metadata = data.TryGetProperty("metadata", out var entries) && entries.ValueKind == JsonValueKind.Object
            ? entries.EnumerateObject().ToDictionary(entry => entry.Name, entry => entry.Value.GetString() ?? string.Empty, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);
        var checkout = new CheckoutNotification(
            Required(data, "id"),
            string.Equals(Optional(data, "payment_status"), "paid", StringComparison.Ordinal),
            data.TryGetProperty("amount_total", out var amount) && amount.ValueKind == JsonValueKind.Number ? amount.GetInt64() : null,
            Optional(data, "currency"),
            metadata,
            Optional(data, "payment_intent"));
        return new PaymentNotification(id, type, providerType, account, checkout);
    }

    private static string Required(JsonElement element, string name) =>
        element.GetProperty(name).GetString() ?? throw new FormatException();

    private static string? Optional(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value.GetString() : null;
}
