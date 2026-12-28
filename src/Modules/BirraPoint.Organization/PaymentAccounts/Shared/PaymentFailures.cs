using BirraPoint.Organization.Errors;
using BuildingBlocks.Payments;
using Microsoft.Extensions.Logging;

namespace BirraPoint.Organization.PaymentAccounts.Shared;

internal static partial class PaymentFailures
{
    /// <summary>Logs the failure, which carries nothing sensitive (FR-286), and turns it into the module's error.</summary>
    public static OrganizationException Report(this ILogger logger, PaymentException exception)
    {
        LogFailure(logger, exception.Error, exception.ProviderCode);
        return OrganizationException.PaymentsUnavailable(exception);
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Payment operation failed: {Error} ({ProviderCode})")]
    private static partial void LogFailure(ILogger logger, PaymentError error, string? providerCode);
}
