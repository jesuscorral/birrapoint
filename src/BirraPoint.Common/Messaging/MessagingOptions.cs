using Microsoft.Extensions.Options;

namespace BirraPoint.Common.Messaging;

/// <summary>Settings of the integration-event bus (ADR-0045), bound from the <c>Messaging</c> section. The section is
/// shared with the legacy dispatcher during the drain; keys of the other block are ignored. Unset intervals keep the
/// library's defaults (R-108-4).</summary>
public sealed class MessagingOptions
{
    public const string SectionName = "Messaging";

    /// <summary>Smallest accepted interval.</summary>
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>Holds application start until the bus and its receive endpoints are up. Off by default: with the database
    /// unreachable the bus cannot start, and the host must still come up so liveness stays green while readiness
    /// reports the outage; the bus then connects once the database answers. Tests turn it on so that a publish right
    /// after start finds its subscriptions.</summary>
    public bool WaitUntilStarted { get; set; }

    public MessagingRetryOptions Retry { get; } = new();

    public MessagingTransportOptions Transport { get; } = new();

    public MessagingOutboxOptions Outbox { get; } = new();

    public MessagingInboxOptions Inbox { get; } = new();

    /// <summary>Returns an error message, or null when the options are valid.</summary>
    public string? Validate()
    {
        if (Retry.Attempts < 1)
        {
            return $"{SectionName}:Retry:{nameof(MessagingRetryOptions.Attempts)} must be at least 1.";
        }

        foreach (var (name, value) in new[]
        {
            ("Retry:MinInterval", Retry.MinInterval),
            ("Retry:MaxInterval", Retry.MaxInterval),
            ("Retry:Delta", Retry.Delta),
        })
        {
            if (value < MinimumInterval)
            {
                return $"{SectionName}:{name} must be at least 100 ms.";
            }
        }

        if (Retry.MaxInterval < Retry.MinInterval)
        {
            return $"{SectionName}:Retry:MaxInterval must not be shorter than MinInterval.";
        }

        foreach (var (name, value) in new (string, TimeSpan?)[]
        {
            ("Transport:PollingInterval", Transport.PollingInterval),
            ("Transport:MaintenanceInterval", Transport.MaintenanceInterval),
            ("Transport:QueueCleanupInterval", Transport.QueueCleanupInterval),
            ("Outbox:QueryDelay", Outbox.QueryDelay),
        })
        {
            if (value is { } interval && interval < MinimumInterval)
            {
                return $"{SectionName}:{name} must be at least 100 ms.";
            }
        }

        // The inbox row must outlive every redelivery of its message: all attempts at the longest backoff.
        if (Inbox.DuplicateDetectionWindow <= Retry.MaxInterval * Retry.Attempts)
        {
            return $"{SectionName}:Inbox:DuplicateDetectionWindow must be longer than Retry:MaxInterval x Retry:Attempts.";
        }

        return null;
    }
}

public sealed class MessagingRetryOptions
{
    /// <summary>Attempts including the first (R-108-5).</summary>
    public int Attempts { get; set; } = 5;

    public TimeSpan MinInterval { get; set; } = TimeSpan.FromSeconds(1);

    public TimeSpan MaxInterval { get; set; } = TimeSpan.FromSeconds(60);

    public TimeSpan Delta { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Retries after the first attempt, as the library counts them.</summary>
    public int RetryLimit => Attempts - 1;
}

public sealed class MessagingTransportOptions
{
    /// <summary>Receive polling of every queue; <c>null</c> keeps the library default.</summary>
    public TimeSpan? PollingInterval { get; set; }

    public TimeSpan? MaintenanceInterval { get; set; }

    public TimeSpan? QueueCleanupInterval { get; set; }

    /// <summary>Queue cleanup follows the maintenance interval unless set, so one setting quiets both loops.</summary>
    public TimeSpan? EffectiveQueueCleanupInterval => QueueCleanupInterval ?? MaintenanceInterval;
}

public sealed class MessagingOutboxOptions
{
    /// <summary>Delay of the outbox delivery and the inbox cleanup queries; <c>null</c> keeps the library default.</summary>
    public TimeSpan? QueryDelay { get; set; }
}

public sealed class MessagingInboxOptions
{
    /// <summary>How long a consumed <c>MessageId</c> is remembered (R-108-5).</summary>
    public TimeSpan DuplicateDetectionWindow { get; set; } = TimeSpan.FromDays(30);
}

internal sealed class MessagingOptionsValidator : IValidateOptions<MessagingOptions>
{
    public ValidateOptionsResult Validate(string? name, MessagingOptions options) =>
        options.Validate() is { } error ? ValidateOptionsResult.Fail(error) : ValidateOptionsResult.Success;
}
