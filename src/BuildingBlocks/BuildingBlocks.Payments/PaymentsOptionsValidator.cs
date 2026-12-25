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

        if (stripe && hasKey)
        {
            var mode = isProduction ? "live" : "test";
            if (!IsKey(options.SecretKey!, mode))
            {
                failures.Add($"Stripe:SecretKey must be a {mode} secret or restricted key (sk_{mode}_ or rk_{mode}_) here.");
            }
        }

        // A live key has no place next to the simulator either.
        if (simulated && !isProduction && hasKey && IsKey(options.SecretKey!, "live"))
        {
            failures.Add("Stripe:SecretKey is a live key: it is only accepted in production.");
        }

        if (stripe && hasSecret && !HasPrefix(options.WebhookSecret!, "whsec_"))
        {
            failures.Add("Stripe:WebhookSecret must be a webhook signing secret (whsec_).");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static bool Is(string? value, string provider) =>
        string.Equals(value?.Trim(), provider, StringComparison.OrdinalIgnoreCase);

    private static bool IsKey(string value, string mode) => HasPrefix(value, $"sk_{mode}_") || HasPrefix(value, $"rk_{mode}_");

    private static bool HasPrefix(string value, string prefix) => value.Trim().StartsWith(prefix, StringComparison.Ordinal);
}
