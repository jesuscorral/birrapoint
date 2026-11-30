namespace BirraPoint.Judging.Domain;

/// <summary>What <see cref="TastingTable.Assign"/> changed: the judges added and removed, and the rows the caller has to delete
/// from the context (a removed judge or sample leaves the table's collections, but its row is only deleted on save).</summary>
internal sealed record TableAssignmentChange(
    IReadOnlyList<Guid> AddedJudgeIds,
    IReadOnlyList<Guid> RemovedJudgeIds,
    IReadOnlyList<TableJudge> RemovedJudges,
    IReadOnlyList<TableSample> RemovedSamples);
