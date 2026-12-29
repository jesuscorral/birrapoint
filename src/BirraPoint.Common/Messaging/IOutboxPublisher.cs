using MassTransit;

namespace BirraPoint.Common.Messaging;

/// <summary>The only way a module publishes an integration event (FR-123): the message is staged in the shared outbox
/// and leaves with the commit of the scope's unit of work, whichever context saves it (FR-096).</summary>
public interface IOutboxPublisher
{
    Task PublishAsync<T>(T message, CancellationToken cancellationToken = default)
        where T : class;

    /// <summary>Like <see cref="PublishAsync{T}(T, CancellationToken)"/>, but the consumers get it only once
    /// <paramref name="delay"/> has passed. Where the transport polls slowly, up to one poll later (ADR-0025).</summary>
    Task PublishAsync<T>(T message, TimeSpan delay, CancellationToken cancellationToken = default)
        where T : class;
}

/// <summary>Thin wrapper over the scoped publish endpoint, which the bus outbox replaces with its staging one. The
/// root bus is never injected: its publishes bypass the outbox (R-108-2).</summary>
internal sealed class OutboxPublisher(IPublishEndpoint publishEndpoint) : IOutboxPublisher
{
    public Task PublishAsync<T>(T message, CancellationToken cancellationToken = default)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(message);
        return publishEndpoint.Publish(message, cancellationToken);
    }

    public Task PublishAsync<T>(T message, TimeSpan delay, CancellationToken cancellationToken = default)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(message);
        return publishEndpoint.Publish(message, context => context.Delay = delay, cancellationToken);
    }
}
