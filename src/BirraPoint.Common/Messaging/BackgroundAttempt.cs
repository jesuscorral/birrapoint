using MassTransit;

namespace BirraPoint.Common.Messaging;

/// <summary>Which delivery attempt a background consumer is running and whether it is the last one the retry policy allows
/// (FR-135, ADR-0047). <see cref="Number"/> is 1-based; the library's retry counter restarts when a message is redelivered
/// after a restart, so the number is informational.</summary>
public readonly record struct BackgroundAttempt(int Number, bool IsFinal)
{
    public static BackgroundAttempt From(ConsumeContext context, MessagingOptions options)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);
        return From(context.GetRetryAttempt(), options.Retry.Attempts);
    }

    /// <summary>Builds the attempt from the library's retry counter and the configured attempts.</summary>
    /// <param name="retryAttempt">Zero on the first attempt, as <c>GetRetryAttempt()</c> reports it.</param>
    /// <param name="attempts">Configured attempts including the first (<c>Messaging:Retry:Attempts</c>).</param>
    public static BackgroundAttempt From(int retryAttempt, int attempts)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(retryAttempt);
        ArgumentOutOfRangeException.ThrowIfLessThan(attempts, 1);
        var number = retryAttempt + 1;
        return new BackgroundAttempt(number, number >= attempts);
    }
}
