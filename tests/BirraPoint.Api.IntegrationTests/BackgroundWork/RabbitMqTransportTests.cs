using System.Collections.Concurrent;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using Microsoft.Extensions.Logging;

namespace BirraPoint.Api.IntegrationTests.BackgroundWork;

/// <summary>The guarantees of the bus on a real RabbitMQ with the production wiring (FR-395, FR-396, FR-399, FR-400, FR-410).</summary>
public sealed class RabbitMqTransportTests(SpikePostgresFixture postgres) : IClassFixture<SpikePostgresFixture>
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);

    private static async Task<string> NewVirtualHostAsync() => await (await RabbitMqServer.SharedAsync()).NewVirtualHostAsync();

    private static Task ConsumedAsync(BackgroundHost host, Guid id) =>
        EventualAssert.TrueAsync(() => Task.FromResult(host.Probe.Consumed.ContainsKey(id)), $"message {id} consumed", Wait);

    // FR-395, FR-123: the message leaves with the commit, and the reaction commits its own work.
    [Fact]
    public async Task AMessageLeavesOnlyWithTheCommitAndItsReactionIsSaved()
    {
        await using var host = await BackgroundHost.StartAsync(postgres.AdminConnectionString, rabbitMq: await NewVirtualHostAsync());
        var rolledBack = Guid.NewGuid();
        var committed = Guid.NewGuid();

        await host.PublishAndRollBackAsync(new RecordedMessage(rolledBack));
        await host.PublishAsync(new RecordedMessage(committed));

        await ConsumedAsync(host, committed);
        await EventualAssert.EqualAsync(1L, () => host.CountRowsAsync($"recorded-{committed}"), "the reaction was saved", Wait);
        Assert.False(host.Probe.Consumed.ContainsKey(rolledBack));
        Assert.Equal(0, await host.CountAsync("SELECT count(*) FROM pg_namespace WHERE nspname = 'transport'"));
    }

    // FR-124: a second delivery of the same message has no effect.
    [Fact]
    public async Task ARedeliveryHasNoSecondEffect()
    {
        await using var host = await BackgroundHost.StartAsync(postgres.AdminConnectionString, rabbitMq: await NewVirtualHostAsync());
        var repeated = Guid.NewGuid();
        var messageId = Guid.NewGuid();
        await host.PublishDirectAsync(new RecordedMessage(repeated), messageId);
        await ConsumedAsync(host, repeated);
        await EventualAssert.EqualAsync(1L, () => host.CountRowsAsync($"recorded-{repeated}"), "first delivery saved", Wait);

        var deliveries = await DeliveriesAsync();
        await host.PublishDirectAsync(new RecordedMessage(repeated), messageId);
        await EventualAssert.TrueAsync(async () => await DeliveriesAsync() > deliveries, "the second delivery arrived", Wait);

        Assert.Equal(1, host.Probe.Handled[repeated]);
        Assert.Equal(1, await host.CountRowsAsync($"recorded-{repeated}"));

        Task<long> DeliveriesAsync() => MessagingDb.CountAsync(
            host.ConnectionString, "SELECT coalesce(max(\"ReceiveCount\"), 0)::bigint FROM messaging.\"InboxState\" WHERE \"MessageId\" = @id", ("id", messageId));
    }

    // FR-126, FR-396: the configured attempts, then the error queue of its reaction, while others are handled.
    [Fact]
    public async Task AFailingMessageEndsInTheErrorQueueOfItsReactionWhileOthersFlow()
    {
        var address = await NewVirtualHostAsync();
        await using var host = await BackgroundHost.StartAsync(postgres.AdminConnectionString, attempts: 3, rabbitMq: address);
        var failing = Guid.NewGuid();
        var other = Guid.NewGuid();
        await host.PublishAsync(new AlwaysFailingMessage(failing));
        await host.PublishAsync(new RecordedMessage(other));

        await ConsumedAsync(host, other);
        await EventualAssert.TrueAsync(
            async () => await RabbitMqServer.WaitingAsync(address, "AlwaysFailing_error") == 1, "the message in its error queue", Wait);

        Assert.Equal([0, 1, 2], host.Probe.RetryAttemptsOf(failing));
        Assert.Equal(0, await RabbitMqServer.WaitingAsync(address, "AlwaysFailing"));
    }

    // FR-396: a restart of the broker keeps the exchanges, although the library takes internal messages for temporary ones.
    [Fact]
    public async Task TheExchangesOfInternalMessagesArePermanent()
    {
        var address = await NewVirtualHostAsync();
        await using var host = await BackgroundHost.StartAsync(postgres.AdminConnectionString, rabbitMq: address);
        var server = await RabbitMqServer.SharedAsync();

        foreach (var exchange in new[] { "bgtest.recorded", "bgtest.always-failing", "Recorded" })
        {
            Assert.True(await server.ExchangeIsPermanentAsync(address, exchange), exchange);
        }
    }

    // FR-400: the reaction works in the transaction of the delivery, and its notices wait for the commit.
    [Fact]
    public async Task NoticesRunAfterTheReactionIsSavedAndNeverWhenItFails()
    {
        var address = await NewVirtualHostAsync();
        await using var host = await BackgroundHost.StartAsync(postgres.AdminConnectionString, attempts: 2, rabbitMq: address);
        var good = Guid.NewGuid();
        var bad = Guid.NewGuid();
        await host.PublishAsync(new AfterCommitMessage(bad, Fails: true));
        await host.PublishAsync(new AfterCommitMessage(good, Fails: false));

        await EventualAssert.TrueAsync(() => Task.FromResult(host.Probe.Notices.ContainsKey(good)), "the notice of the good one", Wait);
        await EventualAssert.TrueAsync(
            async () => await RabbitMqServer.WaitingAsync(address, "AfterCommit_error") == 1, "the bad one in its error queue", Wait);

        Assert.True(host.Probe.Notices[good], "the notice ran after the consumer returned");
        Assert.True(host.Probe.SharedConnection[good], "the consumer worked inside the transaction of the delivery");
        Assert.Equal(2, host.Probe.RetryAttemptsOf(bad).Count);
        Assert.False(host.Probe.Notices.ContainsKey(bad), "a failed reaction sent its notice");
        Assert.Equal(0, await host.CountRowsAsync($"after-commit-{bad}"));
    }

    // FR-410: a longer wait of another message does not hold a shorter one.
    [Fact]
    public async Task ADelayedMessageArrivesWhenItsTimeIsOver()
    {
        var address = await NewVirtualHostAsync();
        await using var host = await BackgroundHost.StartAsync(postgres.AdminConnectionString, rabbitMq: address);
        var anHour = Guid.NewGuid();
        var delayed = Guid.NewGuid();
        var prompt = Guid.NewGuid();
        var published = DateTimeOffset.UtcNow;
        await host.PublishAsync(new RecordedMessage(anHour), TimeSpan.FromHours(1));
        await host.PublishAsync(new RecordedMessage(delayed), TimeSpan.FromSeconds(4));
        await host.PublishAsync(new RecordedMessage(prompt));

        await ConsumedAsync(host, prompt);
        await ConsumedAsync(host, delayed);

        var waited = host.Probe.Consumed[delayed] - published;
        Assert.InRange(waited, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8));
        Assert.Equal(1, await RabbitMqServer.WaitingAsync(address, "bgtest.recorded_delay_long"));
        Assert.False(host.Probe.Consumed.ContainsKey(anHour));
    }

    // FR-410: the free plan deletes queues without use. The message stays in the outbox until the queue is back.
    [Fact]
    public async Task ADelayedMessageSurvivesThatItsQueueIsMissing()
    {
        var address = await NewVirtualHostAsync();
        await using var host = await BackgroundHost.StartAsync(
            postgres.AdminConnectionString, rabbitMq: address, settings: new Dictionary<string, string?> { ["Messaging:Outbox:QueryDelay"] = "00:10:00" });
        await EventualAssert.TrueAsync(
            async () => await RabbitMqServer.WaitingAsync(address, "bgtest.recorded_delay_short") is not null, "the queue exists", Wait);
        await Task.Delay(TimeSpan.FromSeconds(7), TestContext.Current.CancellationToken); // past the declaration that follows the start
        await RabbitMqServer.DeleteQueueAsync(address, "bgtest.recorded_delay_short");
        var delayed = Guid.NewGuid();

        await host.PublishAsync(new RecordedMessage(delayed), TimeSpan.FromSeconds(1));

        await EventualAssert.TrueAsync(() => Task.FromResult(host.Probe.Consumed.ContainsKey(delayed)), "the message arrived", TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task AMessageThatWasNotDeclaredAsDelayedIsRefused()
    {
        await using var host = await BackgroundHost.StartAsync(postgres.AdminConnectionString, rabbitMq: await NewVirtualHostAsync());

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => host.PublishAsync(new AlwaysFailingMessage(Guid.NewGuid()), TimeSpan.FromSeconds(1)));

        Assert.Contains("AddDelayedMessage", refused.Message, StringComparison.Ordinal);
    }

    // FR-399
    [Fact]
    public async Task ThePasswordOfTheBrokerIsNeverLogged()
    {
        using var logs = new CapturedLogs();
        var address = await NewVirtualHostAsync();
        var wrong = address.Replace(RabbitMqServer.Password, "wrong-password-51c2", StringComparison.Ordinal);
        var quick = new Dictionary<string, string?> { ["Messaging:WaitUntilStarted"] = "false" };
        await using (await BackgroundHost.StartAsync(postgres.AdminConnectionString, rabbitMq: wrong, settings: quick, logs: logs))
        {
            await EventualAssert.TrueAsync(() => Task.FromResult(logs.Lines.Any(l => l.Contains("Connection Failed", StringComparison.Ordinal))), "a failed connection was logged", Wait);
        }

        await using (var host = await BackgroundHost.StartAsync(postgres.AdminConnectionString, rabbitMq: address, logs: logs))
        {
            var id = Guid.NewGuid();
            await host.PublishAsync(new RecordedMessage(id));
            await ConsumedAsync(host, id);
        }

        Assert.DoesNotContain(logs.Lines, l => l.Contains(RabbitMqServer.Password, StringComparison.Ordinal) || l.Contains("wrong-password", StringComparison.Ordinal));
    }
}

internal sealed class CapturedLogs : ILoggerProvider, ILogger
{
    public ConcurrentQueue<string> Lines { get; } = new();

    public ILogger CreateLogger(string categoryName) => this;

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Lines.Enqueue($"{formatter(state, exception)} {exception}");

    public void Dispose()
    {
    }
}
