namespace BirraPoint.Judging.Domain;

/// <summary>
/// Composite PK (TastingTableId, JudgeId). COI-checked transactionally at assignment (FR-017).
/// Rows are never hard-deleted once evaluations exist — live removal sets RemovedAt (FR-039). Changed only through
/// <see cref="TastingTable"/>.
/// </summary>
internal class TableJudge : TimestampedRow
{
    // For EF Core only.
    private TableJudge()
    {
    }

    public TableJudge(Guid tastingTableId, Guid judgeId, DateTimeOffset? removedAt = null)
    {
        TastingTableId = tastingTableId;
        JudgeId = judgeId;
        RemovedAt = removedAt;
    }

    public Guid TastingTableId { get; private set; }

    public Guid JudgeId { get; private set; }

    public DateTimeOffset? RemovedAt { get; private set; }

    /// <summary>Marks the judge as having left the table (FR-039); a row already removed keeps its first instant.</summary>
    public void Remove(DateTimeOffset removedAt) => RemovedAt ??= removedAt;
}
