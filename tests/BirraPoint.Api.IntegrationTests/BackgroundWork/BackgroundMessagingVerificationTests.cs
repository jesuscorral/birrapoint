// CA1812: consumers, messages and contexts are created by the DI container and MassTransit, never with new.
// CA1515: MassTransit emits dynamic proxy types and xUnit needs public fixtures; the message and consumer types below stay internal on purpose (they prove internal records route).
#pragma warning disable CA1812, CA1515
using System.Collections.Concurrent;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Common.Messaging;
using BirraPoint.Common.Persistence;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace BirraPoint.Api.IntegrationTests.BackgroundWork;

/// <summary>
/// Verifies, on the real PostgreSQL SQL transport and the production messaging wiring (<c>AddBirraPointMessaging</c>,
/// <c>AddBirraPointConsumer</c>), what the background-work design relies on (FR-134, FR-135, SC-049, ADR-0047):
/// (a) an internal record message published through <see cref="IOutboxPublisher"/> reaches its internal consumer only when the
/// scope commits; (b) <c>GetRetryAttempt()</c> counts 0..Attempts-1 under <c>Messaging:Retry</c>, then the message lands in
/// <c>&lt;queue&gt;_error</c> while other messages keep flowing; (c) a write made through <see cref="IIsolatedWriter"/> stays
/// committed when the consumer then throws and the consumer's own writes roll back. The message and consumer types are
/// test-owned and internal, exactly like the module's background messages.
/// </summary>
public sealed class BackgroundMessagingVerificationTests(SpikePostgresFixture postgres) : IClassFixture<SpikePostgresFixture>
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);

    // FR-134: published through the shared outbox from a scope that commits, the message reaches its internal consumer,
    // and the consumer's own write commits with its inbox row.
    [Fact]
    public async Task AnInternalRecordPublishedFromACommittingScopeReachesItsInternalConsumer()
    {
        await using var host = await BackgroundHost.StartAsync(postgres.AdminConnectionString);
        var id = Guid.NewGuid();

        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IOutboxPublisher>()
                .PublishAsync(new RecordedMessage(id), TestContext.Current.CancellationToken);
            var db = scope.ServiceProvider.GetRequiredService<BackgroundDbContext>();
            db.Rows.Add(new BackgroundRow { Id = Guid.NewGuid(), Name = $"published-{id}" });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await EventualAssert.TrueAsync(() => Task.FromResult(host.Probe.Consumed.ContainsKey(id)), "message reached the internal consumer", Wait);
        await EventualAssert.EqualAsync(
            1L, () => host.CountRowsAsync($"recorded-{id}"), "the consumer's own write committed", Wait);
        Assert.Equal(1, await host.CountRowsAsync($"published-{id}"));
    }

    // FR-316: a delayed message keeps its delay through the outbox and the transport.
    [Fact]
    public async Task ADelayedMessageIsNotDeliveredBeforeItsTime()
    {
        await using var host = await BackgroundHost.StartAsync(postgres.AdminConnectionString);
        var delayed = Guid.NewGuid();
        var prompt = Guid.NewGuid();
        var published = DateTimeOffset.UtcNow;

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var publisher = scope.ServiceProvider.GetRequiredService<IOutboxPublisher>();
            await publisher.PublishAsync(new RecordedMessage(delayed), TimeSpan.FromSeconds(4), TestContext.Current.CancellationToken);
            await publisher.PublishAsync(new RecordedMessage(prompt), TestContext.Current.CancellationToken);
            var db = scope.ServiceProvider.GetRequiredService<BackgroundDbContext>();
            db.Rows.Add(new BackgroundRow { Id = Guid.NewGuid(), Name = $"published-{delayed}" });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await EventualAssert.TrueAsync(() => Task.FromResult(host.Probe.Consumed.ContainsKey(prompt)), "the prompt message arrived", Wait);
        await EventualAssert.TrueAsync(() => Task.FromResult(host.Probe.Consumed.ContainsKey(delayed)), "the delayed message arrived", Wait);
        Assert.True(host.Probe.Consumed[delayed] - published >= TimeSpan.FromSeconds(3.5), "not before its time");
    }

    // FR-134: a scope that rolls back publishes nothing; a control message sent through the same path afterwards is
    // consumed, so the rolled-back one would have been by then.
    [Fact]
    public async Task AnInternalRecordPublishedFromARolledBackScopeIsNeverDelivered()
    {
        await using var host = await BackgroundHost.StartAsync(postgres.AdminConnectionString);
        var rolledBack = Guid.NewGuid();

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BackgroundDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
            await scope.ServiceProvider.GetRequiredService<IOutboxPublisher>()
                .PublishAsync(new RecordedMessage(rolledBack), TestContext.Current.CancellationToken);
            db.Rows.Add(new BackgroundRow { Id = Guid.NewGuid(), Name = $"published-{rolledBack}" });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            await transaction.RollbackAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(0, await host.CountAsync("SELECT count(*) FROM messaging.\"OutboxMessage\""));

        var control = Guid.NewGuid();
        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IOutboxPublisher>()
                .PublishAsync(new RecordedMessage(control), TestContext.Current.CancellationToken);
            var db = scope.ServiceProvider.GetRequiredService<BackgroundDbContext>();
            db.Rows.Add(new BackgroundRow { Id = Guid.NewGuid(), Name = $"published-{control}" });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await EventualAssert.TrueAsync(() => Task.FromResult(host.Probe.Consumed.ContainsKey(control)), "control message consumed", Wait);
        Assert.False(host.Probe.Consumed.ContainsKey(rolledBack), "the rolled-back message was delivered");
        Assert.Equal(0, await host.CountRowsAsync($"recorded-{rolledBack}"));
        Assert.Equal(0, await host.CountRowsAsync($"published-{rolledBack}"));
    }

    // FR-135, SC-049: a consumer that always throws sees retry attempts 0..Attempts-1, the message then sits in the
    // consumer's _error queue, and another message published meanwhile is consumed.
    [Fact]
    public async Task AnAlwaysFailingConsumerSeesRetryAttemptsInOrderThenTheMessageLandsInTheErrorQueueWhileOthersFlow()
    {
        const int attempts = 4;
        await using var host = await BackgroundHost.StartAsync(
            postgres.AdminConnectionString, attempts, TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(500));
        var failing = Guid.NewGuid();
        var failingMessageId = Guid.NewGuid();
        await host.PublishDirectAsync(new AlwaysFailingMessage(failing), failingMessageId);

        await EventualAssert.TrueAsync(
            () => Task.FromResult(host.Probe.RetryAttemptsOf(failing).Count >= 1), "the failing consumer ran", Wait);

        var other = Guid.NewGuid();
        await host.PublishDirectAsync(new RecordedMessage(other), Guid.NewGuid());
        await EventualAssert.TrueAsync(() => Task.FromResult(host.Probe.Consumed.ContainsKey(other)), "another message consumed during the retries", Wait);
        var otherConsumedAt = host.Probe.Consumed[other];

        var errorQueues = await EventualAssert.ValueAsync(
            () => MassTransitDb.QueuesHoldingAsync(host.ConnectionString, failingMessageId, "_error"),
            queues => queues.Count > 0, "failing message in its error queue", TimeSpan.FromSeconds(40));
        Assert.Equal(
            $"{await MassTransitDb.ConsumerQueueOfAsync(host.ConnectionString, "bgtest.always-failing")}_error", Assert.Single(errorQueues));

        Assert.Equal(Enumerable.Range(0, attempts), host.Probe.RetryAttemptsOf(failing));
        Assert.True(otherConsumedAt < host.Probe.LastAttemptAt(failing), "the other message was consumed before the failing one made its last attempt");
        Assert.Equal(0, await MassTransitDb.PendingDeliveriesAsync(host.ConnectionString, failingMessageId));
    }

    // R-151-2: the isolated write commits on its own connection, flushes its own after-commit queue, and survives the
    // consumer throwing, while the consumer's own write in the consumer transaction rolls back on every attempt.
    [Fact]
    public async Task AnIsolatedWriteStaysCommittedWhenTheConsumerThrowsAndItsOwnWritesRollBack()
    {
        const int attempts = 3;
        await using var host = await BackgroundHost.StartAsync(
            postgres.AdminConnectionString, attempts, TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(200));
        var id = Guid.NewGuid();
        var messageId = Guid.NewGuid();
        await host.PublishDirectAsync(new IsolatedWriteMessage(id), messageId);

        await EventualAssert.ValueAsync(
            () => MassTransitDb.QueuesHoldingAsync(host.ConnectionString, messageId, "_error"),
            queues => queues.Count > 0, "message in its error queue after the last attempt", TimeSpan.FromSeconds(30));

        Assert.Equal(attempts, host.Probe.IsolatedAttempts.Count);
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            Assert.Equal(1, await host.CountRowsAsync($"isolated-{id}-{attempt}"));
            Assert.Equal(0, await host.CountRowsAsync($"consumer-{id}-{attempt}"));
        }

        Assert.All(host.Probe.IsolatedAttempts, a => Assert.NotEqual(a.ConsumerBackendPid, a.IsolatedBackendPid));
        Assert.All(host.Probe.IsolatedAttempts, a => Assert.True(a.AfterCommitRanBeforeRunAsyncReturned, "the isolated scope's after-commit queue was flushed"));
    }
}

[EntityName("bgtest.recorded")]
[MessageUrn("birrapoint:bgtest.recorded:v1")]
internal sealed record RecordedMessage(Guid Id);

[EntityName("bgtest.always-failing")]
[MessageUrn("birrapoint:bgtest.always-failing:v1")]
internal sealed record AlwaysFailingMessage(Guid Id);

[EntityName("bgtest.isolated-write")]
[MessageUrn("birrapoint:bgtest.isolated-write:v1")]
internal sealed record IsolatedWriteMessage(Guid Id);

[EntityName("bgtest.after-commit")]
[MessageUrn("birrapoint:bgtest.after-commit:v1")]
internal sealed record AfterCommitMessage(Guid Id, bool Fails);

internal sealed class BackgroundRow
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;
}

internal sealed class BackgroundDbContext(DbContextOptions<BackgroundDbContext> options, SharedTransaction? shared = null)
    : BirraPointDbContext(options, "bgtest", shared)
{
    public DbSet<BackgroundRow> Rows => Set<BackgroundRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<BackgroundRow>(e =>
        {
            e.ToTable("rows");
            e.HasKey(x => x.Id);
        });
    }
}

internal sealed record IsolatedAttempt(int Attempt, int ConsumerBackendPid, int IsolatedBackendPid, bool AfterCommitRanBeforeRunAsyncReturned);

/// <summary>Thread-safe sink the test consumers write to.</summary>
internal sealed class BackgroundProbe
{
    private readonly ConcurrentQueue<(Guid Id, int Attempt, DateTimeOffset At)> _retryAttempts = new();
    private readonly ConcurrentQueue<IsolatedAttempt> _isolated = new();

    public ConcurrentDictionary<Guid, DateTimeOffset> Consumed { get; } = new();

    /// <summary>Times each message was handled, redeliveries included.</summary>
    public ConcurrentDictionary<Guid, int> Handled { get; } = new();

    /// <summary>For each message, whether the consumer had returned when its after-commit notice ran.</summary>
    public ConcurrentDictionary<Guid, bool> Notices { get; } = new();

    public ConcurrentDictionary<Guid, bool> Returned { get; } = new();

    /// <summary>For each message, whether the module's context was inside the transaction of the delivery.</summary>
    public ConcurrentDictionary<Guid, bool> SharedConnection { get; } = new();

    public IReadOnlyList<IsolatedAttempt> IsolatedAttempts => [.. _isolated.OrderBy(a => a.Attempt)];

    public void RecordRetryAttempt(Guid id, int attempt) => _retryAttempts.Enqueue((id, attempt, DateTimeOffset.UtcNow));

    public IReadOnlyList<int> RetryAttemptsOf(Guid id) => [.. _retryAttempts.Where(a => a.Id == id).Select(a => a.Attempt)];

    public DateTimeOffset LastAttemptAt(Guid id) => _retryAttempts.Where(a => a.Id == id).Max(a => a.At);

    public void RecordIsolated(IsolatedAttempt attempt) => _isolated.Enqueue(attempt);
}

internal sealed class RecordedConsumer(BackgroundDbContext db, BackgroundProbe probe) : IConsumer<RecordedMessage>
{
    public async Task Consume(ConsumeContext<RecordedMessage> context)
    {
        db.Rows.Add(new BackgroundRow { Id = Guid.NewGuid(), Name = $"recorded-{context.Message.Id}" });
        await db.SaveChangesAsync(context.CancellationToken);
        probe.Handled.AddOrUpdate(context.Message.Id, 1, (_, times) => times + 1);
        probe.Consumed[context.Message.Id] = DateTimeOffset.UtcNow;
    }
}

internal sealed class AlwaysFailingConsumer(BackgroundProbe probe) : IConsumer<AlwaysFailingMessage>
{
    public Task Consume(ConsumeContext<AlwaysFailingMessage> context)
    {
        probe.RecordRetryAttempt(context.Message.Id, context.GetRetryAttempt());
        throw new InvalidOperationException("always fails");
    }
}

/// <summary>Queues a notice for after the commit and, when asked, fails after it.</summary>
internal sealed class AfterCommitConsumer(
    BackgroundDbContext db, MessagingDbContext messaging, IAfterCommit afterCommit, BackgroundProbe probe) : IConsumer<AfterCommitMessage>
{
    public async Task Consume(ConsumeContext<AfterCommitMessage> context)
    {
        var id = context.Message.Id;
        if (context.Message.Fails)
        {
            // First of all: an attempt that the database itself breaks is an attempt too.
            probe.RecordRetryAttempt(id, context.GetRetryAttempt());
        }

        db.Rows.Add(new BackgroundRow { Id = Guid.NewGuid(), Name = $"after-commit-{id}" });
        await db.SaveChangesAsync(context.CancellationToken);
        probe.SharedConnection[id] = ReferenceEquals(db.Database.GetDbConnection(), messaging.Database.GetDbConnection())
            && messaging.Database.CurrentTransaction is not null;
        afterCommit.Enqueue(() =>
        {
            probe.Notices[id] = probe.Returned.ContainsKey(id);
            return Task.CompletedTask;
        });
        if (context.Message.Fails)
        {
            throw new InvalidOperationException("fails after asking for the notice");
        }

        probe.Returned[id] = true;
    }
}

internal sealed class IsolatedWriteConsumer(BackgroundDbContext db, IIsolatedWriter writer, BackgroundProbe probe) : IConsumer<IsolatedWriteMessage>
{
    public async Task Consume(ConsumeContext<IsolatedWriteMessage> context)
    {
        var id = context.Message.Id;
        var attempt = context.GetRetryAttempt();

        db.Rows.Add(new BackgroundRow { Id = Guid.NewGuid(), Name = $"consumer-{id}-{attempt}" });
        await db.SaveChangesAsync(context.CancellationToken);
        var consumerPid = (await db.Database.SqlQueryRaw<int>("SELECT pg_backend_pid() AS \"Value\"").ToListAsync(context.CancellationToken))[0];

        var isolatedPid = 0;
        var afterCommitRan = false;
        await writer.RunAsync(
            async (services, cancellationToken) =>
            {
                var isolated = services.GetRequiredService<BackgroundDbContext>();
                isolated.Rows.Add(new BackgroundRow { Id = Guid.NewGuid(), Name = $"isolated-{id}-{attempt}" });
                await isolated.SaveChangesAsync(cancellationToken);
                isolatedPid = (await isolated.Database.SqlQueryRaw<int>("SELECT pg_backend_pid() AS \"Value\"").ToListAsync(cancellationToken))[0];
                services.GetRequiredService<IAfterCommit>().Enqueue(() =>
                {
                    afterCommitRan = true;
                    return Task.CompletedTask;
                });
            },
            context.CancellationToken);

        probe.RecordIsolated(new IsolatedAttempt(attempt, consumerPid, isolatedPid, afterCommitRan));
        throw new InvalidOperationException("always fails after the isolated write");
    }
}

/// <summary>A minimal host with the production persistence and messaging wiring over a database of its own, one test-owned
/// context in schema <c>bgtest</c> and the three test consumers.</summary>
internal sealed class BackgroundHost : IAsyncDisposable
{
    private BackgroundHost(IHost host, BackgroundProbe probe, string connectionString)
    {
        Host = host;
        Probe = probe;
        ConnectionString = connectionString;
    }

    public IHost Host { get; }

    public BackgroundProbe Probe { get; }

    public string ConnectionString { get; }

    public IServiceProvider Services => Host.Services;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
        Justification = "Test-only: the database name is a generated GUID and the schema script is generated by EF from the test model.")]
    private static async Task<string> CreateDatabaseAsync(string adminConnectionString)
    {
        var database = $"bgwork_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(adminConnectionString))
        {
            await admin.OpenAsync(TestContext.Current.CancellationToken);
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{database}\"", admin);
            await create.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        var connectionString = new NpgsqlConnectionStringBuilder(adminConnectionString) { Database = database }.ConnectionString;

        await using (var messaging = new MessagingDbContext(new DbContextOptionsBuilder<MessagingDbContext>().UseNpgsql(connectionString).Options))
        {
            await messaging.Database.MigrateAsync(TestContext.Current.CancellationToken);
        }

        await using (var background = new BackgroundDbContext(new DbContextOptionsBuilder<BackgroundDbContext>().UseNpgsql(connectionString).Options))
        {
            await background.Database.ExecuteSqlRawAsync(background.Database.GenerateCreateScript(), TestContext.Current.CancellationToken);
        }

        return connectionString;
    }

    public static async Task<BackgroundHost> StartAsync(
        string adminConnectionString, int attempts = 3, TimeSpan? minInterval = null, TimeSpan? maxInterval = null, TimeSpan? delta = null,
        string? rabbitMq = null, IDictionary<string, string?>? settings = null, ILoggerProvider? logs = null,
        bool holdOutbox = false, string? database = null)
    {
        var connectionString = database ?? await CreateDatabaseAsync(adminConnectionString);
        var probe = new BackgroundProbe();
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Configuration["ConnectionStrings:db"] = connectionString;
        builder.Configuration["Messaging:WaitUntilStarted"] = "true";
        builder.Configuration["Messaging:Retry:Attempts"] = attempts.ToString(System.Globalization.CultureInfo.InvariantCulture);
        builder.Configuration["Messaging:Retry:MinInterval"] = (minInterval ?? TimeSpan.FromMilliseconds(200)).ToString("c", System.Globalization.CultureInfo.InvariantCulture);
        builder.Configuration["Messaging:Retry:MaxInterval"] = (maxInterval ?? TimeSpan.FromMilliseconds(500)).ToString("c", System.Globalization.CultureInfo.InvariantCulture);
        builder.Configuration["Messaging:Retry:Delta"] = (delta ?? TimeSpan.FromMilliseconds(200)).ToString("c", System.Globalization.CultureInfo.InvariantCulture);

        if (rabbitMq is not null)
        {
            builder.Configuration["Messaging:Transport:Type"] = "RabbitMq";
            builder.Configuration["ConnectionStrings:rabbitmq"] = rabbitMq;
        }

        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            builder.Configuration[key] = value;
        }

        if (logs is not null)
        {
            builder.Logging.AddProvider(logs);
            builder.Logging.SetMinimumLevel(LogLevel.Debug);
        }

        builder.Services.AddSingleton(probe);
        builder.Services.AddBirraPointDbContext<BackgroundDbContext>();
        builder.Services.AddBirraPointConsumer<RecordedConsumer>();
        builder.Services.AddBirraPointConsumer<AlwaysFailingConsumer>();
        builder.Services.AddBirraPointConsumer<IsolatedWriteConsumer>();
        builder.Services.AddBirraPointConsumer<AfterCommitConsumer>();
        builder.Services.AddDelayedMessage<RecordedMessage>();
        builder.Services.AddBirraPointMessaging(builder.Configuration);

        if (holdOutbox)
        {
            foreach (var delivery in builder.Services.Where(d => d.ImplementationType?.Name.StartsWith("BusOutboxDeliveryService", StringComparison.Ordinal) == true).ToList())
            {
                builder.Services.Remove(delivery);
            }
        }

        var host = builder.Build();
        try
        {
            await host.StartAsync(TestContext.Current.CancellationToken);
        }
        catch
        {
            host.Dispose();
            throw;
        }

        return new BackgroundHost(host, probe, connectionString);
    }

    /// <summary>Publishes straight on the root bus (no outbox) with a fixed message id, the way a broker redelivers.</summary>
    public async Task PublishDirectAsync<T>(T message, Guid messageId)
        where T : class
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IBus>()
            .Publish(message, context => context.MessageId = messageId, TestContext.Current.CancellationToken);
    }

    /// <summary>Publishes the way a slice does: staged with a row of its own and committed.</summary>
    public async Task PublishAsync<T>(T message, TimeSpan? delay = null)
        where T : class
    {
        await using var scope = Services.CreateAsyncScope();
        var publisher = scope.ServiceProvider.GetRequiredService<IOutboxPublisher>();
        await (delay is { } wait
            ? publisher.PublishAsync(message, wait, TestContext.Current.CancellationToken)
            : publisher.PublishAsync(message, TestContext.Current.CancellationToken));
        var db = scope.ServiceProvider.GetRequiredService<BackgroundDbContext>();
        db.Rows.Add(new BackgroundRow { Id = Guid.NewGuid(), Name = "published" });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    public async Task PublishAndRollBackAsync<T>(T message)
        where T : class
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BackgroundDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await scope.ServiceProvider.GetRequiredService<IOutboxPublisher>().PublishAsync(message, TestContext.Current.CancellationToken);
        db.Rows.Add(new BackgroundRow { Id = Guid.NewGuid(), Name = "rolled-back" });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await transaction.RollbackAsync(TestContext.Current.CancellationToken);
    }

    public Task<long> CountRowsAsync(string name) =>
        MessagingDb.CountAsync(ConnectionString, "SELECT count(*) FROM bgtest.rows WHERE \"Name\" = @name", ("name", name));

    public Task<long> CountAsync(string sql) => MessagingDb.CountAsync(ConnectionString, sql);

    public async ValueTask DisposeAsync()
    {
        await Host.StopAsync(CancellationToken.None);
        Host.Dispose();
    }
}
