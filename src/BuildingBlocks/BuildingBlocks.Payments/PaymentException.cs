namespace BuildingBlocks.Payments;

/// <summary>Why a payment operation failed.</summary>
public enum PaymentError
{
    /// <summary>The provider refused the request: repeating it unchanged will fail again.</summary>
    Rejected,

    /// <summary>Network failure, timeout, rate limit or provider fault: it can be retried.</summary>
    ProviderUnavailable,

    /// <summary>The same request, with the same idempotency key, is still being answered: what it creates may exist soon.
    /// Repeating it unchanged later gives its answer.</summary>
    AlreadyInProgress,

    /// <summary>This environment has no payment keys.</summary>
    NotConfigured,

    /// <summary>A notification whose signature or content cannot be accepted.</summary>
    InvalidNotification,
}

/// <summary>
/// A failed payment operation. It never carries keys, signatures, bodies or the provider's own message; for diagnosis it
/// has the provider's error code.
/// </summary>
public sealed class PaymentException : Exception
{
    public PaymentException()
        : this(PaymentError.Rejected, "The payment operation failed.")
    {
    }

    public PaymentException(string message)
        : this(PaymentError.Rejected, message)
    {
    }

    public PaymentException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public PaymentException(PaymentError error, string message, string? providerCode = null)
        : base(message)
    {
        Error = error;
        ProviderCode = providerCode;
    }

    /// <summary>The kind of failure.</summary>
    public PaymentError Error { get; }

    /// <summary>The provider's error code, when it sent one.</summary>
    public string? ProviderCode { get; }
}
