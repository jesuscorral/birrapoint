using System.Reflection;
using MassTransit;

namespace BirraPoint.Common.Messaging;

/// <summary>A message a module publishes with a delay (see <see cref="MessagingServiceCollectionExtensions.AddDelayedMessage{T}"/>).</summary>
internal sealed record DelayedMessageRegistration(Type MessageType)
{
    public string EntityName { get; } = MessageType.GetCustomAttribute<EntityNameAttribute>()?.EntityName
        ?? throw new InvalidOperationException($"{MessageType.Name} needs an [EntityName] to be published with a delay.");
}

/// <summary>The messages that may be published with a delay. RabbitMQ needs a queue where each waits (FR-410).</summary>
internal sealed class DelayedMessages(IEnumerable<DelayedMessageRegistration> registrations)
{
    private readonly Dictionary<Type, string> _entityNames = registrations.DistinctBy(r => r.MessageType).ToDictionary(r => r.MessageType, r => r.EntityName);

    public IReadOnlyCollection<string> EntityNames => _entityNames.Values;

    public string EntityNameOf(Type message) => _entityNames.GetValueOrDefault(message)
        ?? throw new InvalidOperationException(
            $"{message.Name} is published with a delay but its module does not declare it with {nameof(MessagingServiceCollectionExtensions.AddDelayedMessage)}.");
}
