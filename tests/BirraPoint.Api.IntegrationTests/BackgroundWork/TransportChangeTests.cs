using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Common.Messaging;
using BirraPoint.Host.Common.Persistence;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace BirraPoint.Api.IntegrationTests.BackgroundWork;

/// <summary>Changing the transport of an application with work in flight (FR-395, FR-398, SC-143).</summary>
public sealed class TransportChangeTests(SpikePostgresFixture postgres) : IClassFixture<SpikePostgresFixture>
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);

    private static async Task CheckAsync(string connectionString, params string[] consumerQueues)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await TransportDrainGuard.EnsureDrainedAsync(connection, consumerQueues, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task OnlyMessagesThatSomebodyWouldHandleStopTheStart()
    {
        await using var host = await BackgroundHost.StartAsync(postgres.AdminConnectionString, attempts: 1);
        await CheckAsync(host.ConnectionString, "Recorded", "AlwaysFailing");

        var failing = Guid.NewGuid();
        await host.PublishDirectAsync(new AlwaysFailingMessage(Guid.NewGuid()), failing);
        await EventualAssert.TrueAsync(
            async () => (await MassTransitDb.QueuesHoldingAsync(host.ConnectionString, failing, "_error")).Count > 0, "in the error queue", Wait);
        await EventualAssert.OutboxDrainedAsync(host.ConnectionString, Wait);
        await CheckAsync(host.ConnectionString, "Recorded", "AlwaysFailing");

        // One that waits for its time counts.
        await host.PublishAsync(new RecordedMessage(Guid.NewGuid()), TimeSpan.FromHours(1));
        await EventualAssert.EqualAsync(
            1L, () => host.CountAsync("SELECT count(*) FROM transport.message_delivery d JOIN transport.queue q ON q.id = d.queue_id WHERE q.type = 1"),
            "the delayed message waits in the transport", Wait);

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => CheckAsync(host.ConnectionString, "Recorded", "AlwaysFailing"));
        Assert.Contains("1 messages (Recorded: 1)", refused.Message, StringComparison.Ordinal);

        // The reaction no longer exists in this build.
        await CheckAsync(host.ConnectionString, "AlwaysFailing");
    }

    [Fact]
    public async Task ADatabaseThatNeverHadTheTransportProceeds() =>
        await CheckAsync(await SharedPostgres.CreateEmptyDatabaseAsync("e"), "Recorded");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatTheOutboxHadNotSentIsSentByTheNewTransport(bool toRabbitMq)
    {
        var address = await (await RabbitMqServer.SharedAsync()).NewVirtualHostAsync();
        var plain = Guid.NewGuid();
        var delayed = Guid.NewGuid();
        await using var before = await BackgroundHost.StartAsync(
            postgres.AdminConnectionString, rabbitMq: toRabbitMq ? null : address, holdOutbox: true);
        await before.PublishAsync(new RecordedMessage(plain));
        await before.PublishAsync(new RecordedMessage(delayed), TimeSpan.FromHours(1));
        await before.Host.StopAsync(TestContext.Current.CancellationToken);

        await using (var scope = before.Services.CreateAsyncScope())
        {
            await OutboxAddresses.RetargetAsync(
                scope.ServiceProvider.GetRequiredService<MessagingDbContext>(),
                new TransportChoice(toRabbitMq ? new Uri(address) : null), TestContext.Current.CancellationToken);
        }

        await using var after = await BackgroundHost.StartAsync(
            postgres.AdminConnectionString, rabbitMq: toRabbitMq ? address : null, database: before.ConnectionString);

        foreach (var id in new[] { plain, delayed })
        {
            await EventualAssert.TrueAsync(() => Task.FromResult(after.Probe.Consumed.ContainsKey(id)), $"message {id} consumed", Wait);
        }
    }
}
