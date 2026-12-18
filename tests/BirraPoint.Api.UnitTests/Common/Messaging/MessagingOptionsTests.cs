using BirraPoint.Common.Messaging;
using Microsoft.Extensions.Configuration;

namespace BirraPoint.Api.UnitTests.Common.Messaging;

/// <summary>Defaults and validation of the messaging settings (FR-126, FR-127, R-108-4, R-108-5).</summary>
public sealed class MessagingOptionsTests
{
    private static MessagingOptions Bind(Dictionary<string, string?> values)
    {
        var options = new MessagingOptions();
        new ConfigurationBuilder().AddInMemoryCollection(values).Build().GetSection(MessagingOptions.SectionName).Bind(options);
        return options;
    }

    [Fact]
    public void DefaultsKeepTheRetryPolicyOfTheOldBlockAndTheLibraryDefaultsForPolling()
    {
        var options = new MessagingOptions();

        Assert.Equal(5, options.Retry.Attempts);
        Assert.Equal(TimeSpan.FromSeconds(1), options.Retry.MinInterval);
        Assert.Equal(TimeSpan.FromSeconds(60), options.Retry.MaxInterval);
        Assert.Equal(TimeSpan.FromSeconds(2), options.Retry.Delta);
        Assert.Equal(TimeSpan.FromDays(30), options.Inbox.DuplicateDetectionWindow);
        Assert.Null(options.Transport.PollingInterval);
        Assert.Null(options.Transport.MaintenanceInterval);
        Assert.Null(options.Transport.QueueCleanupInterval);
        Assert.Null(options.Outbox.QueryDelay);
        Assert.Null(options.Validate());
    }

    [Fact]
    public void ValuesBindFromTheMessagingSectionUsingTheEnvironmentKeys()
    {
        var options = Bind(new Dictionary<string, string?>
        {
            ["Messaging:Transport:PollingInterval"] = "00:10:00",
            ["Messaging:Transport:MaintenanceInterval"] = "00:10:00",
            ["Messaging:Outbox:QueryDelay"] = "00:10:00",
            ["Messaging:Inbox:DuplicateDetectionWindow"] = "7.00:00:00",
            ["Messaging:Retry:Attempts"] = "3",
        });

        Assert.Equal(TimeSpan.FromMinutes(10), options.Transport.PollingInterval);
        Assert.Equal(TimeSpan.FromMinutes(10), options.Transport.MaintenanceInterval);
        Assert.Equal(TimeSpan.FromMinutes(10), options.Outbox.QueryDelay);
        Assert.Equal(TimeSpan.FromDays(7), options.Inbox.DuplicateDetectionWindow);
        Assert.Equal(3, options.Retry.Attempts);
        Assert.Null(options.Validate());
    }

    [Fact]
    public void BindingIgnoresTheKeysOfTheOldDispatcherSharingTheSection()
    {
        var options = Bind(new Dictionary<string, string?> { ["Messaging:DispatcherEnabled"] = "true", ["Messaging:MaxAttempts"] = "5" });

        Assert.Null(options.Validate());
    }

    [Fact]
    public void RetriesAreOneLessThanTheAttempts() =>
        Assert.Equal(4, new MessagingOptions().Retry.RetryLimit);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void AttemptsBelowOneAreRejected(int attempts)
    {
        var options = new MessagingOptions { Retry = { Attempts = attempts } };

        Assert.Contains("Attempts", options.Validate(), StringComparison.Ordinal);
    }

    [Fact]
    public void RetryIntervalsBelow100MillisecondsAreRejected()
    {
        Assert.NotNull(new MessagingOptions { Retry = { MinInterval = TimeSpan.FromMilliseconds(99) } }.Validate());
        Assert.NotNull(new MessagingOptions { Retry = { MaxInterval = TimeSpan.FromMilliseconds(99) } }.Validate());
        Assert.NotNull(new MessagingOptions { Retry = { Delta = TimeSpan.FromMilliseconds(99) } }.Validate());
        Assert.Null(new MessagingOptions { Retry = { MinInterval = TimeSpan.FromMilliseconds(100) } }.Validate());
    }

    [Fact]
    public void MaxIntervalBelowMinIntervalIsRejected() =>
        Assert.NotNull(new MessagingOptions { Retry = { MinInterval = TimeSpan.FromSeconds(10), MaxInterval = TimeSpan.FromSeconds(5) } }.Validate());

    [Fact]
    public void PollingMaintenanceCleanupAndQueryDelayBelow100MillisecondsAreRejected()
    {
        var tooShort = TimeSpan.FromMilliseconds(99);

        Assert.NotNull(new MessagingOptions { Transport = { PollingInterval = tooShort } }.Validate());
        Assert.NotNull(new MessagingOptions { Transport = { MaintenanceInterval = tooShort } }.Validate());
        Assert.NotNull(new MessagingOptions { Transport = { QueueCleanupInterval = tooShort } }.Validate());
        Assert.NotNull(new MessagingOptions { Outbox = { QueryDelay = tooShort } }.Validate());
    }

    [Fact]
    public void DuplicateWindowThatDoesNotOutlastTheRetrySpanIsRejected()
    {
        // The inbox row must outlive every redelivery: attempts x max interval.
        var span = TimeSpan.FromSeconds(5 * 60);

        Assert.NotNull(new MessagingOptions { Inbox = { DuplicateDetectionWindow = span } }.Validate());
        Assert.NotNull(new MessagingOptions { Inbox = { DuplicateDetectionWindow = TimeSpan.FromMinutes(1) } }.Validate());
        Assert.Null(new MessagingOptions { Inbox = { DuplicateDetectionWindow = span + TimeSpan.FromSeconds(1) } }.Validate());
    }

    [Fact]
    public void QueueCleanupFollowsTheMaintenanceIntervalUnlessSetExplicitly()
    {
        var followed = new MessagingOptions { Transport = { MaintenanceInterval = TimeSpan.FromMinutes(10) } };
        var explicitCleanup = new MessagingOptions
        {
            Transport = { MaintenanceInterval = TimeSpan.FromMinutes(10), QueueCleanupInterval = TimeSpan.FromMinutes(20) },
        };

        Assert.Equal(TimeSpan.FromMinutes(10), followed.Transport.EffectiveQueueCleanupInterval);
        Assert.Equal(TimeSpan.FromMinutes(20), explicitCleanup.Transport.EffectiveQueueCleanupInterval);
        Assert.Null(new MessagingOptions().Transport.EffectiveQueueCleanupInterval);
    }
}
