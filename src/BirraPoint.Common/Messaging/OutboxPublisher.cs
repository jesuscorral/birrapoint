using BirraPoint.Common.Messaging.RabbitMq;
using MassTransit;

namespace BirraPoint.Common.Messaging;

/// <summary>Thin wrapper over the scoped publish endpoint, which the bus outbox replaces with its staging one. The
/// root bus is never injected: its publishes bypass the outbox (R-108-2).</summary>
internal sealed class OutboxPublisher(
    IPublishEndpoint publishEndpoint, ISendEndpointProvider sendEndpoints, TransportChoice transport, DelayedMessages delayed) : IOutboxPublisher
{
    public Task PublishAsync<T>(T message, CancellationToken cancellationToken = default)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(message);
        return publishEndpoint.Publish(message, cancellationToken);
    }

    public async Task PublishAsync<T>(T message, TimeSpan delay, CancellationToken cancellationToken = default)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(message);
        var entityName = delayed.EntityNameOf(typeof(T));
        if (transport.RabbitMq is null)
        {
            await publishEndpoint.Publish(message, context => context.Delay = delay, cancellationToken).ConfigureAwait(false);
            return;
        }

        // The broker counts whole milliseconds; one more keeps the message from arriving before its time.
        var wait = TimeSpan.FromMilliseconds(Math.Max(0, Math.Ceiling(delay.TotalMilliseconds)) + 1);
        var endpoint = await sendEndpoints.GetSendEndpoint(new Uri($"exchange:{DelayQueues.For(entityName, delay)}")).ConfigureAwait(false);
        await endpoint.Send(message, context => context.TimeToLive = wait, cancellationToken).ConfigureAwait(false);
    }
}
