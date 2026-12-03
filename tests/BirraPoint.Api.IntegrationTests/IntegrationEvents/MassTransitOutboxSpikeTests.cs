using MassTransit;
using MassTransit.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

/// <summary>
/// Spike of MassTransit 8.5.12 against our persistence conventions (R-108-2, R-108-5, FR-096): module-like contexts
/// on the scope's shared connection and unit of work, the PostgreSQL SQL transport and the EF outbox/inbox. Real
/// transport on a Testcontainers database, as in production. Library behaviour is verified here before any
/// production code moves.
/// <para>
/// Verified topology: ONE default bus whose bus outbox and consumer inbox live in one context (<c>ContextA</c>, the
/// shared messaging context); every other context only takes part through the scope's shared transaction.
/// The <c>Typed*</c> tests document why one typed bus per module (MultiBus) cannot carry the bus outbox in 8.5.12.
/// </para>
/// </summary>
public sealed class MassTransitOutboxSpikeTests(SpikePostgresFixture postgres) : IClassFixture<SpikePostgresFixture>
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    // FR-096: a publish through the bus outbox is a pending change of the outbox context (A); one SaveChanges on context B
    // commits both atomically, so the outbox row exists after a save that only B's entities caused.
    [Fact]
    public async Task OutboxRowCommitsWhenOnlyAnotherContextSaves()
    {
        await using var host = await SpikeHost.StartAsync(postgres.AdminConnectionString, new SpikeSettings { DeliveryServiceOnA = false });
        var id = Guid.NewGuid();

        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IPublishEndpoint>().Publish(new SpikeMessage(id, "a"), TestContext.Current.CancellationToken);

            var b = scope.ServiceProvider.GetRequiredService<ContextB>();
            b.Things.Add(new SpikeThing { Id = Guid.NewGuid(), Name = "b" });
            await b.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(1, await SpikeDb.CountAsync(host.ConnectionString, "SELECT count(*) FROM spike_a.\"OutboxMessage\""));
        Assert.Equal(1, await SpikeDb.CountAsync(host.ConnectionString, "SELECT count(*) FROM spike_a.\"OutboxState\""));
        Assert.Equal(1, await SpikeDb.CountAsync(host.ConnectionString, "SELECT count(*) FROM spike_b.things"));
    }

    // FR-096, R-108-2: with the delivery service on, the committed outbox row reaches a consumer whose context is another one.
    [Fact]
    public async Task MessagePublishedThroughTheBusOutboxIsDeliveredToAConsumer()
    {
        await using var host = await SpikeHost.StartAsync(postgres.AdminConnectionString);
        var id = Guid.NewGuid();

        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IPublishEndpoint>().Publish(new SpikeMessage(id, "a"), TestContext.Current.CancellationToken);

            var b = scope.ServiceProvider.GetRequiredService<ContextB>();
            b.Things.Add(new SpikeThing { Id = Guid.NewGuid(), Name = "from-scope" });
            await b.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await EventualAssert.TrueAsync(() => Task.FromResult(host.Probe.Consumed.ContainsKey(id)), "message delivered to the consumer", Wait);
        await EventualAssert.EqualAsync(
            2L, () => SpikeDb.CountAsync(host.ConnectionString, "SELECT count(*) FROM spike_b.things"), "scope entity and consumer entity committed", Wait);
    }

    // FR-096: an explicit rollback of the shared transaction discards the outbox row and the entities; nothing is delivered.
    [Fact]
    public async Task RollbackOfTheSharedTransactionLeavesNoOutboxRowAndNoDelivery()
    {
        await using var host = await SpikeHost.StartAsync(postgres.AdminConnectionString);
        var rolledBack = Guid.NewGuid();

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var b = scope.ServiceProvider.GetRequiredService<ContextB>();
            await using var transaction = await b.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);

            await scope.ServiceProvider.GetRequiredService<IPublishEndpoint>().Publish(new SpikeMessage(rolledBack, "rolled-back"), TestContext.Current.CancellationToken);
            b.Things.Add(new SpikeThing { Id = Guid.NewGuid(), Name = "rolled-back" });
            await b.SaveChangesAsync(TestContext.Current.CancellationToken);

            await transaction.RollbackAsync(TestContext.Current.CancellationToken);
        }

        await AssertNothingDeliveredAsync(host, rolledBack);
    }

    // FR-096: a failed save (duplicate key on context B) rolls back the unit of work including A's outbox row.
    [Fact]
    public async Task FailedSaveRollsBackTheOutboxRowAndNothingIsDelivered()
    {
        await using var host = await SpikeHost.StartAsync(postgres.AdminConnectionString);
        var duplicateKey = Guid.NewGuid();
        var failed = Guid.NewGuid();

        await using (var seed = host.Services.CreateAsyncScope())
        {
            var b = seed.ServiceProvider.GetRequiredService<ContextB>();
            b.Things.Add(new SpikeThing { Id = duplicateKey, Name = "existing" });
            await b.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IPublishEndpoint>().Publish(new SpikeMessage(failed, "failed"), TestContext.Current.CancellationToken);

            var b = scope.ServiceProvider.GetRequiredService<ContextB>();
            b.Things.Add(new SpikeThing { Id = duplicateKey, Name = "duplicate" });
            await Assert.ThrowsAsync<DbUpdateException>(() => b.SaveChangesAsync(TestContext.Current.CancellationToken));
        }

        await AssertNothingDeliveredAsync(host, failed);
    }

    // FR-096, R-108-2: the consumer's outbox transaction runs on the scope's single connection, the shared-transaction
    // interceptor sees it begin, and the after-commit hook observes the commit only after the consumer returned.
    [Fact]
    public async Task ConsumerTransactionRunsOnTheScopeConnectionAndItsCommitIsObservedAfterTheConsumer()
    {
        await using var host = await SpikeHost.StartAsync(postgres.AdminConnectionString);
        var id = Guid.NewGuid();
        await PublishDirectToTransportAsync(host, new SpikeMessage(id, "ok"));

        await EventualAssert.TrueAsync(() => Task.FromResult(host.Probe.Consumed.ContainsKey(id)), "consumer ran", Wait);
        var view = Assert.Single(host.Probe.Views);
        Assert.True(view.ConnectionIsScopeConnection, "the consumer's context uses the scope's NpgsqlConnection");
        Assert.True(view.TransactionOpenOnSharedTransaction, "SharedTransaction.Current is set while the consumer runs");
        Assert.True(view.ContextHasTransaction, "the consumer's context has a transaction");
        // R-108-3: the consumer outbox transaction is configured at Read Committed.
        Assert.Equal("read committed", view.TransactionIsolation);

        var scopePrefix = $"scope={view.ScopeId}|";
        var commit = await EventualAssert.ValueAsync(
            () => Task.FromResult(host.Probe.Events.FirstOrDefault(e => e.Kind == "commit" && e.At >= view.At && e.Detail.StartsWith(scopePrefix, StringComparison.Ordinal))),
            e => e is not null,
            "commit of the consumer transaction observed after the consumer body ran",
            Wait);
        Assert.Contains("sharedCleared=True", commit!.Detail, StringComparison.Ordinal);
        Assert.Equal(1, await SpikeDb.CountAsync(host.ConnectionString, "SELECT count(*) FROM spike_b.things"));
    }

    // FR-096: when the consumer throws, its transaction never commits: no entity, no commit event, shared state clean.
    [Fact]
    public async Task FailingConsumerNeverCommitsAndTheAfterCommitHookDoesNotFire()
    {
        await using var host = await SpikeHost.StartAsync(postgres.AdminConnectionString, new SpikeSettings { RetryLimit = 2 });
        var id = Guid.NewGuid();
        await PublishDirectToTransportAsync(host, new SpikeMessage(id, "boom"));

        await EventualAssert.EqualAsync(3, () => Task.FromResult(host.Probe.Attempts.GetValueOrDefault(id)), "initial attempt plus 2 retries", Wait);
        await EventualAssert.TrueAsync(async () => await ErrorQueueDepthAsync(host, "Recording") == 1, "message in the error queue", Wait);

        // MassTransit commits an earlier transaction of the consumer scope (the inbox state row) before the consumer
        // runs; what must never happen is a commit after the consumer body ran and threw, and every attempt must end in
        // a rollback event the after-commit queue can clear on.
        var views = host.Probe.Views.ToList();
        Assert.Equal(3, views.Count);
        Assert.All(views, v =>
        {
            var scopePrefix = $"scope={v.ScopeId}|";
            var inScope = host.Probe.Events.Where(e => e.Detail.StartsWith(scopePrefix, StringComparison.Ordinal)).ToList();
            Assert.DoesNotContain(inScope, e => e.Kind == "commit" && e.At >= v.At);
            Assert.Contains(inScope, e => e.Kind == "rollback" && e.At >= v.At);
        });
        Assert.Equal(0, await SpikeDb.CountAsync(host.ConnectionString, "SELECT count(*) FROM spike_b.things"));
        TestContext.Current.SendDiagnosticMessage(
            $"events on failure: rollback={host.Probe.Count("rollback")} failed={host.Probe.Count("failed")} commit={host.Probe.Count("commit")}");
    }

    // R-108-2: the same MessageId delivered three times has one effect (inbox).
    [Fact]
    public async Task SameMessageIdDeliveredThreeTimesHasOneEffect()
    {
        await using var host = await SpikeHost.StartAsync(postgres.AdminConnectionString);
        var messageId = Guid.NewGuid();
        var payloadId = Guid.NewGuid();
        var message = new SpikeMessage(payloadId, "dup");

        for (var i = 0; i < 3; i++)
        {
            // The root bus publishes straight to the transport; a scoped IBus/IPublishEndpoint is outbox-bound.
            await host.Services.GetRequiredService<IBus>().Publish(message, ctx => ctx.MessageId = messageId, TestContext.Current.CancellationToken);
        }

        await EventualAssert.EqualAsync(
            1L, () => SpikeDb.CountAsync(host.ConnectionString, "SELECT count(*) FROM spike_b.things WHERE \"Name\" = 'dup'"), "first delivery committed", Wait);

        // Control message published last on the same queue: once it is committed the duplicates had their chance.
        await PublishDirectToTransportAsync(host, new SpikeMessage(Guid.NewGuid(), "control"));
        await EventualAssert.EqualAsync(
            1L, () => SpikeDb.CountAsync(host.ConnectionString, "SELECT count(*) FROM spike_b.things WHERE \"Name\" = 'control'"), "control committed", Wait);

        Assert.Equal(1, host.Probe.Attempts[payloadId]);
        Assert.Equal(1, await SpikeDb.CountAsync(host.ConnectionString, "SELECT count(*) FROM spike_b.things WHERE \"Name\" = 'dup'"));
        Assert.Equal(1, await SpikeDb.CountAsync(host.ConnectionString, $"SELECT count(*) FROM spike_a.\"InboxState\" WHERE \"MessageId\" = '{messageId}'"));
        // ReceiveCount is deliberately not asserted: duplicates that arrive together race on the InboxState insert and
        // may be collapsed or retried, so how often the inbox counted them varies. The invariant is one effect, one row.
    }

    // R-108-5: a consumer that always throws is attempted retries+1 times with backoff, ends in <queue>_error, and
    // another message type keeps being delivered meanwhile.
    [Fact]
    public async Task AlwaysFailingConsumerRetriesWithBackoffThenLandsInTheErrorQueueWhileOtherMessagesFlow()
    {
        var settings = new SpikeSettings
        {
            RetryLimit = 4,
            RetryMin = TimeSpan.FromMilliseconds(300),
            RetryMax = TimeSpan.FromSeconds(2),
            RetryDelta = TimeSpan.FromMilliseconds(200),
        };
        await using var host = await SpikeHost.StartAsync(postgres.AdminConnectionString, settings);
        var failing = Guid.NewGuid();
        await host.Services.GetRequiredService<IBus>().Publish(new AlwaysFailsMessage(failing), TestContext.Current.CancellationToken);

        // While the failing message is backing off, other messages are consumed.
        var others = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            var other = Guid.NewGuid();
            others.Add(other);
            await host.Services.GetRequiredService<IBus>().Publish(new OtherMessage(other), TestContext.Current.CancellationToken);
            await EventualAssert.TrueAsync(() => Task.FromResult(host.Probe.Consumed.ContainsKey(other)), "other message delivered during retries", Wait);
        }

        // Order-based, not wall-clock: the other messages were consumed before the failing one reached the error queue.
        var othersDone = others.Max(o => host.Probe.Consumed[o]);

        await EventualAssert.TrueAsync(async () => await ErrorQueueDepthAsync(host, "AlwaysFailing") == 1, "failing message in the error queue", TimeSpan.FromSeconds(30));
        var lastAttemptAt = host.Probe.Events.Where(e => e.Kind == "attempt").Max(e => e.At);
        Assert.True(othersDone < lastAttemptAt, "the other messages were consumed before the failing message made its last attempt, hence before it reached the error queue");
        var attempts = host.Probe.Attempts[failing];
        TestContext.Current.SendDiagnosticMessage($"attempts for Exponential({settings.RetryLimit}, ...) = {attempts}");
        // R-108-5: Exponential(4, ...) is four retries after the first attempt: five attempts in total.
        Assert.Equal(settings.RetryLimit + 1, attempts);

        var stamps = host.Probe.Events.Where(e => e.Kind == "attempt").Select(e => e.At).OrderBy(t => t).ToList();
        var gaps = stamps.Zip(stamps.Skip(1), (a, b) => b - a).ToList();
        Assert.True(gaps[^1] > gaps[0], $"backoff grows: {string.Join(", ", gaps.Select(g => g.TotalMilliseconds.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)))} ms");
        Assert.All(others, o => Assert.True(host.Probe.Consumed.ContainsKey(o)));
    }

    // R-108-2 finding: with one typed bus per module (MultiBus) the EF bus outbox cannot be bound to a typed bus.
    // UseBusOutbox replaces IScopedBusContextProvider<IBus> (the default bus), so the typed provider keeps publishing
    // straight to the transport: nothing is written to the outbox and a rollback does not stop the message.
    [Fact]
    public async Task TypedBusPublishBypassesTheEfBusOutboxAndEscapesARollback()
    {
        await using var host = await SpikeHost.StartAsync(
            postgres.AdminConnectionString, new SpikeSettings { MultiBus = true, DeliveryServiceOnA = false });
        var escaped = Guid.NewGuid();
        var observer = new PostedObserver();
        using var handle = host.Services.GetRequiredService<IBusA>().ConnectPublishObserver(observer);

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var b = scope.ServiceProvider.GetRequiredService<ContextB>();
            await using var transaction = await b.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
            var provider = scope.ServiceProvider.GetRequiredService<IScopedBusContextProvider<IBusA>>();
            await provider.Context.PublishEndpoint.Publish(new SpikeMessage(escaped, "escaped"), TestContext.Current.CancellationToken);
            b.Things.Add(new SpikeThing { Id = Guid.NewGuid(), Name = "rolled-back" });
            await b.SaveChangesAsync(TestContext.Current.CancellationToken);
            await transaction.RollbackAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(0, await SpikeDb.CountAsync(host.ConnectionString, "SELECT count(*) FROM spike_a.\"OutboxMessage\""));
        Assert.Equal(0, await SpikeDb.CountAsync(host.ConnectionString, "SELECT count(*) FROM spike_b.things"));
        Assert.Contains(escaped, observer.Posted);
    }

    /// <summary>Records the payload ids of messages the bus handed to the transport.</summary>
    private sealed class PostedObserver : IPublishObserver
    {
        public System.Collections.Concurrent.ConcurrentBag<Guid> Posted { get; } = [];

        public Task PrePublish<T>(PublishContext<T> context)
            where T : class => Task.CompletedTask;

        public Task PostPublish<T>(PublishContext<T> context)
            where T : class
        {
            if (context.Message is SpikeMessage message)
            {
                Posted.Add(message.Id);
            }

            return Task.CompletedTask;
        }

        public Task PublishFault<T>(PublishContext<T> context, Exception exception)
            where T : class => Task.CompletedTask;
    }

    // R-108-2 finding: the bus outbox delivery service takes the default IBusControl, which a host of typed buses
    // only does not register, so the host fails to start.
    [Fact]
    public async Task TypedBusOutboxDeliveryServiceCannotStartWithoutTheDefaultBus()
    {
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SpikeHost.StartAsync(postgres.AdminConnectionString, new SpikeSettings { MultiBus = true }));
        Assert.Contains("MassTransit.IBusControl", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>Publishes through the root <see cref="IBus"/>, bypassing the outbox (a scoped publish endpoint is outbox-bound).</summary>
    private static async Task PublishDirectToTransportAsync(SpikeHost host, SpikeMessage message)
    {
        await host.Services.GetRequiredService<IBus>().Publish(message, TestContext.Current.CancellationToken);
    }

    /// <summary>After a rolled-back publish, a control message goes through the same path; once it is consumed the
    /// rolled-back message would have been delivered by then if it existed.</summary>
    private static async Task AssertNothingDeliveredAsync(SpikeHost host, Guid rolledBack)
    {
        Assert.Equal(0, await SpikeDb.CountAsync(host.ConnectionString, "SELECT count(*) FROM spike_a.\"OutboxMessage\""));
        Assert.Equal(0, await SpikeDb.CountAsync(host.ConnectionString, "SELECT count(*) FROM spike_a.\"OutboxState\""));

        var control = Guid.NewGuid();
        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IPublishEndpoint>().Publish(new SpikeMessage(control, "control"), TestContext.Current.CancellationToken);
            var b = scope.ServiceProvider.GetRequiredService<ContextB>();
            b.Things.Add(new SpikeThing { Id = Guid.NewGuid(), Name = "control" });
            await b.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await EventualAssert.TrueAsync(() => Task.FromResult(host.Probe.Consumed.ContainsKey(control)), "control message delivered", Wait);
        Assert.False(host.Probe.Consumed.ContainsKey(rolledBack), "the rolled-back message was delivered");
        Assert.False(host.Probe.Attempts.ContainsKey(rolledBack), "the rolled-back message reached a consumer");
    }

    /// <summary>Messages in <c>&lt;queue&gt;_error</c>: the transport keeps it as the same-named queue of type 2 and
    /// exposes the count as <c>errored</c> in the <c>transport.queues</c> view.</summary>
    private static Task<long> ErrorQueueDepthAsync(SpikeHost host, string queue) =>
        SpikeDb.CountAsync(host.ConnectionString, $"SELECT coalesce(sum(errored), 0) FROM transport.queues WHERE queue_name = '{queue}'");
}
