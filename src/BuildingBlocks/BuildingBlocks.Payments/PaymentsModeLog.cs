using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BuildingBlocks.Payments;

internal enum PaymentsMode
{
    Stripe,
    Simulated,
    Disabled,
}

internal static class PaymentsModes
{
    /// <summary>The mode that validated settings select.</summary>
    public static PaymentsMode Of(PaymentsOptions options)
    {
        if (string.Equals(options.Provider?.Trim(), PaymentsOptions.SimulatedProvider, StringComparison.OrdinalIgnoreCase))
        {
            return PaymentsMode.Simulated;
        }

        return string.IsNullOrWhiteSpace(options.SecretKey) ? PaymentsMode.Disabled : PaymentsMode.Stripe;
    }
}

/// <summary>Says once, when the host starts, whether payments are on. Never a setting's value.</summary>
internal sealed partial class PaymentsModeLog(IOptions<PaymentsOptions> options, ILogger<PaymentsModeLog> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var mode = PaymentsModes.Of(options.Value);
        LogMode(logger, mode);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Payments mode: {Mode}")]
    private static partial void LogMode(ILogger logger, PaymentsMode mode);
}
