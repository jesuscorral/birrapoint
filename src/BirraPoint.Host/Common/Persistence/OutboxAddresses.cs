using BirraPoint.Common.Messaging;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Host.Common.Persistence;

/// <summary>
/// The outbox stores the full address of each message, which only the transport that staged it understands. What was
/// not sent before a change of transport gets the address of the new one, so the change loses nothing in either direction
/// (FR-395, SC-143). A delay is not kept: every reaction to a delayed message looks at its time and waits again.
/// </summary>
internal static class OutboxAddresses
{
    public static Task RetargetAsync(DbContext context, TransportChoice transport, CancellationToken cancellationToken) =>
        transport.RabbitMq is null
            ? context.Database.ExecuteSqlRawAsync(
                """
                UPDATE messaging."OutboxMessage"
                SET "DestinationAddress" = 'topic:' || regexp_replace("DestinationAddress", '^(.*[/:])?([^/:?]+?)(_delay_short|_delay_long)?(\?.*)?$', '\2'),
                    "Properties" = NULL, "ExpirationTime" = NULL
                WHERE "DestinationAddress" ~ '^(rabbitmqs?|amqps?|exchange):'
                """, cancellationToken)
            : context.Database.ExecuteSqlRawAsync(
                """
                UPDATE messaging."OutboxMessage"
                SET "DestinationAddress" = 'exchange:' || regexp_replace("DestinationAddress", '^(.*[/:])?([^/:?]+)(\?.*)?$', '\2'),
                    "Properties" = NULL, "EnqueueTime" = NULL
                WHERE "DestinationAddress" ~ '^(db|topic):'
                """, cancellationToken);
}
