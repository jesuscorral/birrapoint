using MassTransit;

namespace BirraPoint.Common.Messaging;

/// <summary>The only way a module publishes an integration event (FR-123): the message is staged in the shared outbox
/// and leaves with the commit of the scope's unit of work, whichever context saves it (FR-096).</summary>
public interface IOutboxPublisher
{
    Task PublishAsync<T>(T message, CancellationToken cancellationToken = default)
        where T : class;

    /// <summary>Like <see cref="PublishAsync{T}(T, CancellationToken)"/>, but the consumers get it only once
    /// <paramref name="delay"/> has passed. The module declares the message with
    /// <see cref="MessagingServiceCollectionExtensions.AddDelayedMessage{T}"/>. Where the transport polls slowly, up to one poll later (ADR-0025).</summary>
    Task PublishAsync<T>(T message, TimeSpan delay, CancellationToken cancellationToken = default)
        where T : class;
}
