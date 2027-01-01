using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;

namespace BirraPoint.Api.IntegrationTests.BackgroundWork;

/// <summary>The application without its broker (FR-397, SC-141). The outbox only looks by itself every 10 minutes, as in
/// the cloud (ADR-0025), so what arrives was not found by that query. It has a RabbitMQ of its own because it stops it.</summary>
public sealed class RabbitMqOutageTests(SpikePostgresFixture postgres) : IClassFixture<SpikePostgresFixture>
{
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(2);

    private static readonly Dictionary<string, string?> AsInTheCloud = new()
    {
        ["Messaging:Outbox:QueryDelay"] = "00:10:00",
        ["Messaging:WaitUntilStarted"] = "false",
    };

    [Fact]
    public async Task WhatIsSavedWithoutTheBrokerIsDeliveredWhenItComesBack()
    {
        await using var rabbit = await RabbitMqServer.StartAsync();
        var address = await rabbit.NewVirtualHostAsync();
        await rabbit.StopBrokerAsync();
        await using var host = await BackgroundHost.StartAsync(postgres.AdminConnectionString, rabbitMq: address, settings: AsInTheCloud);
        var beforeTheFirstConnection = Guid.NewGuid();
        await host.PublishAsync(new RecordedMessage(beforeTheFirstConnection));
        await rabbit.StartBrokerAsync();
        await ArrivesAsync(host, beforeTheFirstConnection);

        await rabbit.StopBrokerAsync();
        var during = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        await host.PublishAsync(new RecordedMessage(during[0]));
        await Task.Delay(TimeSpan.FromSeconds(12), TestContext.Current.CancellationToken);
        await host.PublishAsync(new RecordedMessage(during[1]));
        await host.PublishAsync(new RecordedMessage(during[2]), TimeSpan.FromSeconds(1));
        Assert.DoesNotContain(during, id => host.Probe.Consumed.ContainsKey(id));
        await rabbit.StartBrokerAsync();

        foreach (var id in during)
        {
            await ArrivesAsync(host, id);
        }
    }

    private static Task ArrivesAsync(BackgroundHost host, Guid id) =>
        EventualAssert.TrueAsync(() => Task.FromResult(host.Probe.Consumed.ContainsKey(id)), $"message {id} arrived after the outage", Limit);
}
