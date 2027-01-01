using Microsoft.Extensions.Configuration;

namespace BirraPoint.Common.Messaging;

/// <summary>The transport of the bus (FR-394, ADR-0059): <c>Messaging:Transport:Type</c> is <c>Postgres</c>, the default, or
/// <c>RabbitMq</c>, whose address is <c>ConnectionStrings:rabbitmq</c>.</summary>
/// <param name="RabbitMq">Address of the broker, or null when the transport is the database. It carries the password: never log it.</param>
public sealed record TransportChoice(Uri? RabbitMq)
{
    internal const string TypeKey = $"{MessagingOptions.SectionName}:Transport:Type";

    private const string AddressKey = "ConnectionStrings:rabbitmq";

    /// <summary>Reads the settings once, while the services are registered. What is wrong stops the start.</summary>
    internal static TransportChoice From(IConfiguration configuration, bool isProduction)
    {
        var type = configuration[TypeKey];
        if (string.IsNullOrWhiteSpace(type) || string.Equals(type, "Postgres", StringComparison.OrdinalIgnoreCase))
        {
            return new TransportChoice((Uri?)null);
        }

        if (!string.Equals(type, "RabbitMq", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"{TypeKey} must be Postgres or RabbitMq, not '{type}'.");
        }

        var address = configuration[AddressKey];
        if (string.IsNullOrWhiteSpace(address))
        {
            throw new InvalidOperationException($"{TypeKey} is RabbitMq but {AddressKey} is not configured.");
        }

        // The messages never repeat the address: it carries the password (FR-399).
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("amqp" or "amqps"))
        {
            throw new InvalidOperationException($"{AddressKey} must be an amqp:// or amqps:// address.");
        }

        return isProduction && !string.Equals(uri.Scheme, "amqps", StringComparison.Ordinal)
            ? throw new InvalidOperationException($"{AddressKey} must be an amqps:// address in production (FR-404).")
            : new TransportChoice(uri);
    }

    // A record prints its members.
    public override string ToString() => RabbitMq is null ? "Postgres" : "RabbitMq";
}

/// <summary>What the start of the host needs to know about the bus before it runs.</summary>
/// <param name="ConsumerQueues">Queue of every consumer of this build.</param>
public sealed record MessagingTopology(TransportChoice Transport, IReadOnlyList<string> ConsumerQueues);
