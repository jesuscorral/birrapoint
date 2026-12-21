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
}
