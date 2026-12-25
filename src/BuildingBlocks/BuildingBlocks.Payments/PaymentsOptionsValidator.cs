using Microsoft.Extensions.Options;

namespace BuildingBlocks.Payments;

/// <summary>The settings a host may start with. Messages name the setting, never its value.</summary>
internal sealed class PaymentsOptionsValidator(bool isProduction) : IValidateOptions<PaymentsOptions>
{
    public ValidateOptionsResult Validate(string? name, PaymentsOptions options)
    {
        var failures = new List<string>();
        var simulated = Is(options.Provider, PaymentsOptions.SimulatedProvider);
        var stripe = string.IsNullOrWhiteSpace(options.Provider) || Is(options.Provider, PaymentsOptions.StripeProvider);

        if (!simulated && !stripe)
        {
            failures.Add("Payments:Provider must be 'Stripe' or 'Simulated'.");
        }

        if (simulated && isProduction)
        {
            failures.Add("Payments:Provider cannot be 'Simulated' in production.");
        }

        var hasKey = !string.IsNullOrWhiteSpace(options.SecretKey);
        var hasSecret = !string.IsNullOrWhiteSpace(options.WebhookSecret);
        if (stripe && hasKey != hasSecret)
        {
            var (missing, present) = hasKey
                ? ("Stripe:WebhookSecret", "Stripe:SecretKey")
                : ("Stripe:SecretKey", "Stripe:WebhookSecret");
            failures.Add($"{missing} is missing: it is required when {present} is set.");
        }

        var mode = isProduction ? "_test_" : "_live_";
        if (hasKey && (HasPrefix(options.SecretKey!, "sk" + mode) || HasPrefix(options.SecretKey!, "rk" + mode)))
        {
            failures.Add(isProduction
                ? "Stripe:SecretKey is a test key: production needs a live one."
                : "Stripe:SecretKey is a live key: it is only accepted in production.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static bool Is(string? value, string provider) =>
        string.Equals(value?.Trim(), provider, StringComparison.OrdinalIgnoreCase);

    private static bool HasPrefix(string value, string prefix) => value.Trim().StartsWith(prefix, StringComparison.Ordinal);
}
