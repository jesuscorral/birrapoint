using MassTransit;
using RabbitMQ.Client;

namespace BirraPoint.Common.Messaging.RabbitMq;

/// <summary>
/// Where a delayed message waits (FR-410, ADR-0059). RabbitMQ delays messages only with a plugin that the shared plans of
/// CloudAMQP do not have, so each one waits in a queue without consumer until it expires, and the queue then passes it
/// to the exchange of its type. A queue only expires its first message, so short and long waits do not share one.
/// </summary>
internal static class DelayQueues
{
    private const string Short = "_delay_short";

    private const string Long = "_delay_long";

    private static readonly TimeSpan LongestShort = TimeSpan.FromMinutes(5);

    public static string For(string entityName, TimeSpan delay) => entityName + (delay <= LongestShort ? Short : Long);

    public static bool IsOne(Uri? address) =>
        address is not null && (address.AbsolutePath.EndsWith(Short, StringComparison.Ordinal) || address.AbsolutePath.EndsWith(Long, StringComparison.Ordinal));

    /// <summary>Creates the missing queues. Declaring one that exists changes nothing and counts as use, which keeps it
    /// from the cleanup of idle queues of the free plan.</summary>
    public static async Task DeclareAsync(Uri address, IReadOnlyCollection<string> entityNames, CancellationToken cancellationToken)
    {
        // The client enforces every certificate error by default.
        var factory = new ConnectionFactory { Uri = address, ClientProvidedName = "birrapoint-delay-queues", AutomaticRecoveryEnabled = false };
        var connection = await factory.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var _ = connection.ConfigureAwait(false);
        var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await using var __ = channel.ConfigureAwait(false);
        foreach (var entityName in entityNames)
        {
            // As the bus declares it, so whichever comes first is valid for the other.
            await channel.ExchangeDeclareAsync(entityName, ExchangeType.Fanout, durable: true, autoDelete: false, cancellationToken: cancellationToken).ConfigureAwait(false);
            foreach (var name in new[] { entityName + Short, entityName + Long })
            {
                await channel.ExchangeDeclareAsync(name, ExchangeType.Fanout, durable: true, autoDelete: false, cancellationToken: cancellationToken).ConfigureAwait(false);
                await channel.QueueDeclareAsync(
                    name, durable: true, exclusive: false, autoDelete: false,
                    new Dictionary<string, object?>(StringComparer.Ordinal) { [RabbitMQ.Client.Headers.XDeadLetterExchange] = entityName }, cancellationToken: cancellationToken).ConfigureAwait(false);
                await channel.QueueBindAsync(name, name, string.Empty, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
    }
}

/// <summary>Makes the broker return a delayed message that has no queue to wait in. Without it the broker confirms the
/// message and drops it; returned, the send fails and the outbox keeps the message.</summary>
internal sealed class MandatoryDelayFilter : IFilter<SendContext>
{
    public Task Send(SendContext context, IPipe<SendContext> next)
    {
        if (DelayQueues.IsOne(context.DestinationAddress) && context.TryGetPayload<RabbitMqSendContext>(out var rabbitMq))
        {
            rabbitMq.Mandatory = true;
        }

        return next.Send(context);
    }

    public void Probe(ProbeContext context) => context.CreateFilterScope("mandatoryDelay");
}
