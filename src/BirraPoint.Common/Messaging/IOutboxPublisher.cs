using MassTransit;

namespace BirraPoint.Common.Messaging;

/// <summary>The only way a module publishes an integration event (FR-123): the message is staged in the shared outbox
/// and leaves with the commit of the scope's unit of work, whichever context saves it (FR-096).</summary>
public interface IOutboxPublisher
{
    Task PublishAsync<T>(T message, CancellationToken cancellationToken = default)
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
}
