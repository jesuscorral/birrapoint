namespace BirraPoint.Organization.Domain;

/// <summary>A notification that already took effect, so that a repeat is recognised (FR-284, ADR-0052). It holds no
/// content.</summary>
internal sealed class StripeWebhookEvent
{
    public required string EventId { get; init; }

    public required string Type { get; init; }

    public required DateTimeOffset ReceivedAt { get; init; }
}
