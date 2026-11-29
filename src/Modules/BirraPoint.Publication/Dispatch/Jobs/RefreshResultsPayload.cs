namespace BirraPoint.Publication.Dispatch.Jobs;

/// <summary>Payload of a <c>RefreshResults</c> job: the entry whose evaluation was corrected.</summary>
internal sealed record RefreshResultsPayload(Guid BeerEntryId);
