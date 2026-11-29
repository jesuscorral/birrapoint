namespace BirraPoint.Publication.Dispatch.Jobs;

/// <summary>Payload shape enqueued by BundleZipHandler.</summary>
internal sealed record SendResultEmailPayload(Guid ParticipantId);
