using BirraPoint.Common.Domain;

namespace BirraPoint.Publication.Domain;

/// <summary>
/// Where the results pipeline of one finalized competition stands (FR-136, FR-137): the sheets, then the archive. Keyed by the
/// competition (a plain id, no foreign key). It also holds the entries corrected before the archive existed, so a correction
/// is applied after the first generation and never overwritten by it (FR-139).
/// </summary>
internal class ResultsPipeline : ITimestamped
{
    public Guid CompetitionId { get; private set; }

    public DispatchStatus SheetsStatus { get; private set; } = DispatchStatus.Pending;

    public DispatchStatus ArchiveStatus { get; private set; } = DispatchStatus.Pending;

    /// <summary>Entries corrected while the archive was not built yet; replaced (never mutated) so the change is tracked.</summary>
    public List<Guid> PendingRefreshEntryIds { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public static ResultsPipeline Start(Guid competitionId) => new() { CompetitionId = competitionId };

    public void StartSheets() => SheetsStatus = Begin(SheetsStatus, "sheets");

    public void CompleteSheets() => SheetsStatus = Finish(SheetsStatus, "sheets");

    public void RecordSheetsFailure(bool isFinal) => SheetsStatus = Fail(SheetsStatus, isFinal, "sheets");

    public void StartArchive()
    {
        RequireSheetsCompleted();
        ArchiveStatus = Begin(ArchiveStatus, "archive");
    }

    public void RecordArchiveFailure(bool isFinal) => ArchiveStatus = Fail(ArchiveStatus, isFinal, "archive");

    /// <summary>Completes the archive and returns, clearing them, the entries corrected meanwhile: each needs a refresh now.</summary>
    public IReadOnlyList<Guid> CompleteArchive()
    {
        RequireSheetsCompleted();
        ArchiveStatus = Finish(ArchiveStatus, "archive");
        var taken = PendingRefreshEntryIds;
        PendingRefreshEntryIds = [];
        return taken;
    }

    /// <summary>Brings the stages in line with an archive that is stored (so the sheets exist too), whatever they said; returns,
    /// clearing them, the entries corrected meanwhile like <see cref="CompleteArchive"/>.</summary>
    public IReadOnlyList<Guid> ReconcileArchiveCompleted()
    {
        SheetsStatus = DispatchStatus.Completed;
        ArchiveStatus = DispatchStatus.Completed;
        var taken = PendingRefreshEntryIds;
        PendingRefreshEntryIds = [];
        return taken;
    }

    /// <summary>Keeps a correction for later while the archive is not complete and returns <c>true</c>; once it is, returns
    /// <c>false</c> and the caller refreshes the entry itself.</summary>
    public bool RequestRefresh(Guid beerEntryId)
    {
        if (ArchiveStatus == DispatchStatus.Completed)
        {
            return false;
        }

        if (!PendingRefreshEntryIds.Contains(beerEntryId))
        {
            PendingRefreshEntryIds = [.. PendingRefreshEntryIds, beerEntryId];
        }

        return true;
    }

    private void RequireSheetsCompleted()
    {
        if (SheetsStatus != DispatchStatus.Completed)
        {
            throw new InvalidOperationException("The archive starts only after the sheets are complete.");
        }
    }

    private static DispatchStatus Begin(DispatchStatus current, string step) =>
        current is DispatchStatus.Pending or DispatchStatus.Running
            ? DispatchStatus.Running
            : throw new InvalidOperationException($"The {step} step is {current} and cannot start.");

    private static DispatchStatus Finish(DispatchStatus current, string step) =>
        current is DispatchStatus.Pending or DispatchStatus.Running
            ? DispatchStatus.Completed
            : throw new InvalidOperationException($"The {step} step is {current} and cannot complete.");

    private static DispatchStatus Fail(DispatchStatus current, bool isFinal, string step)
    {
        if (current is not (DispatchStatus.Pending or DispatchStatus.Running))
        {
            throw new InvalidOperationException($"The {step} step is {current} and cannot record a failure.");
        }

        return isFinal ? DispatchStatus.Failed : DispatchStatus.Pending;
    }
}
