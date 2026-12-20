namespace BirraPoint.Publication.Domain;

/// <summary>Where a results-pipeline step or a result email stands (FR-137). Stored as text and reported by the dispatch
/// and archive endpoints under these names.</summary>
internal enum DispatchStatus
{
    Pending,
    Running,
    Completed,
    Failed,
}
