using BirraPoint.Common.Domain;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Errors;

namespace BirraPoint.Judging.Domain;

/// <summary>
/// Order fix is one-shot (second attempt → 409). Closed requires every (judge × sample)
/// evaluation submitted and zero open DiscrepancyAlert; Closed is terminal (data-model.md). The aggregate owns the
/// judge and sample assignment (FR-017, FR-039), the fixed tasting order (FR-020) and the close preconditions (FR-032,
/// FR-033); facts that span other aggregates or Organization's contracts are loaded by the handler and passed in.
/// </summary>
internal class TastingTable : Entity
{
    private readonly List<TableJudge> _judges = [];

    private readonly List<TableSample> _samples = [];

    // For EF Core only.
    private TastingTable()
    {
    }

    public TastingTable(Guid competitionId, string name)
    {
        CompetitionId = competitionId;
        Name = name;
    }

    public Guid CompetitionId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public TableState State { get; private set; } = TableState.Open;

    /// <summary>Null until the order is fixed (US6).</summary>
    public Guid? OrderFixedByJudgeId { get; private set; }

    public DateTimeOffset? OrderFixedAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public IReadOnlyCollection<TableJudge> Judges => _judges;

    public IReadOnlyCollection<TableSample> Samples => _samples;

    public void Rename(string name) => Name = name;

    /// <summary>
    /// Makes the table's active judges and samples equal to the given ids: new ones are added, the ones no longer listed leave
    /// the collections. Rows already removed from the table (<see cref="TableJudge.RemovedAt"/>) are not active and are left alone.
    /// The conflict-of-interest check is the caller's (it needs Organization's contracts), before this call.
    /// </summary>
    public TableAssignmentChange Assign(IReadOnlyCollection<Guid> judgeIds, IReadOnlyCollection<Guid> beerEntryIds)
    {
        ArgumentNullException.ThrowIfNull(judgeIds);
        ArgumentNullException.ThrowIfNull(beerEntryIds);

        var judgeIdSet = judgeIds.ToHashSet();
        var beerEntryIdSet = beerEntryIds.ToHashSet();
        var currentJudgeIds = _judges.Where(tj => tj.RemovedAt == null).Select(tj => tj.JudgeId).ToHashSet();

        var judgesToAdd = judgeIdSet.Except(currentJudgeIds).ToList();
        var judgeRowsToRemove = _judges.Where(tj => tj.RemovedAt == null && !judgeIdSet.Contains(tj.JudgeId)).ToList();

        foreach (var judgeId in judgesToAdd)
        {
            _judges.Add(new TableJudge(Id, judgeId));
        }

        foreach (var row in judgeRowsToRemove)
        {
            _judges.Remove(row);
        }

        var currentEntryIds = _samples.Select(ts => ts.BeerEntryId).ToHashSet();
        var entriesToAdd = beerEntryIdSet.Except(currentEntryIds).ToList();
        var sampleRowsToRemove = _samples.Where(ts => !beerEntryIdSet.Contains(ts.BeerEntryId)).ToList();

        foreach (var entryId in entriesToAdd)
        {
            _samples.Add(new TableSample(Id, entryId));
        }

        foreach (var row in sampleRowsToRemove)
        {
            _samples.Remove(row);
        }

        var removedJudgeIds = judgeRowsToRemove.Select(row => row.JudgeId).ToList();
        if (judgesToAdd.Count > 0 || removedJudgeIds.Count > 0)
        {
            Raise(new TableJudgesChangedEvent(CompetitionId, Id, judgesToAdd, removedJudgeIds));
        }

        return new TableAssignmentChange(judgesToAdd, removedJudgeIds, judgeRowsToRemove, sampleRowsToRemove);
    }

    /// <summary>
    /// Live judge removal (FR-039): sets <see cref="TableJudge.RemovedAt"/> on the active rows of the given judges and returns
    /// the ids it affected. Already-removed and unknown judges are ignored. The judges must be loaded.
    /// </summary>
    public IReadOnlyList<Guid> RemoveJudges(IReadOnlyCollection<Guid> judgeIds, DateTimeOffset removedAt)
    {
        ArgumentNullException.ThrowIfNull(judgeIds);

        var rows = _judges.Where(tj => tj.RemovedAt == null && judgeIds.Contains(tj.JudgeId)).ToList();
        foreach (var row in rows)
        {
            row.Remove(removedAt);
            Raise(new JudgeRemoved(CompetitionId, Id, row.JudgeId));
        }

        return rows.Select(row => row.JudgeId).ToList();
    }

    /// <summary>Throws <see cref="JudgingError.TableClosed"/> when the table is closed (terminal); also the first gate of <see cref="Close"/>.</summary>
    public void EnsureNotClosed()
    {
        if (State == TableState.Closed)
        {
            throw new JudgingException(JudgingError.TableClosed, "This table is already closed.");
        }
    }

    /// <summary>
    /// Fixes the tasting order once (US6-4, FR-020): the judge's permutation of the table's samples becomes their sequence.
    /// Throws <see cref="JudgingError.OrderAlreadyFixed"/> — with the fixer's display name as the <c>fixedBy</c> extension
    /// (contracts/rest-api.md) — when it was already fixed, <see cref="JudgingError.InvalidStateTransition"/> when the
    /// competition is not Active or InEvaluation or when the samples changed under the list. The samples must be loaded.
    /// </summary>
    public void FixOrder(
        Guid fixedByJudgeId,
        IReadOnlyList<Guid> orderedBeerEntryIds,
        CompetitionState competitionState,
        string? fixedByDisplayName,
        DateTimeOffset fixedAt)
    {
        ArgumentNullException.ThrowIfNull(orderedBeerEntryIds);

        if (OrderFixedByJudgeId is not null)
        {
            throw new JudgingException(
                JudgingError.OrderAlreadyFixed,
                "The tasting order for this table has already been fixed.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["fixedBy"] = fixedByDisplayName });
        }

        if (competitionState is not (CompetitionState.Active or CompetitionState.InEvaluation))
        {
            throw new JudgingException(
                JudgingError.InvalidStateTransition,
                "Tasting order can only be fixed while the competition is Active or InEvaluation.");
        }

        // Re-validated against the samples as of the row lock, not just the snapshot the wire validator saw: an organizer edit
        // to the table's membership (still allowed while the competition is Active) could otherwise race this call.
        if (!IsExactPermutation(orderedBeerEntryIds, _samples.Select(s => s.BeerEntryId).ToList()))
        {
            throw new JudgingException(
                JudgingError.InvalidStateTransition,
                "The table's samples changed while this order was being fixed; reload and try again.");
        }

        var sequenceByEntryId = orderedBeerEntryIds
            .Select((entryId, index) => (entryId, sequence: index + 1))
            .ToDictionary(x => x.entryId, x => x.sequence);

        foreach (var sample in _samples)
        {
            sample.Sequence(sequenceByEntryId[sample.BeerEntryId]);
        }

        OrderFixedByJudgeId = fixedByJudgeId;
        OrderFixedAt = fixedAt;
        Raise(new TableOrderFixed(CompetitionId, Id, fixedByJudgeId, [.. orderedBeerEntryIds]));
    }

    /// <summary>
    /// The gates for accepting a judge's evaluation (FR-022), in the order they are reported: the competition must be
    /// InEvaluation, the tasting order must be fixed, the table must still be open.
    /// </summary>
    public void EnsureAcceptsEvaluations(CompetitionState competitionState)
    {
        if (competitionState is not CompetitionState.InEvaluation)
        {
            throw new JudgingException(
                JudgingError.InvalidStateTransition,
                "Evaluations can only be submitted while the competition is InEvaluation.");
        }

        if (OrderFixedByJudgeId is null)
        {
            throw new JudgingException(
                JudgingError.OrderNotFixed,
                "The tasting order for this table has not been fixed yet.");
        }

        if (State != TableState.Open)
        {
            throw new JudgingException(
                JudgingError.TableClosed,
                "This table is closed; no further evaluations can be submitted.");
        }
    }

    /// <summary>
    /// Everything that keeps the table from closing, in the order <see cref="Close"/> reports it; empty exactly when it would
    /// succeed (FR-176). An unfixed order is not a rule of its own: it is added as the cause of the missing evaluations.
    /// </summary>
    public IReadOnlyList<TableCloseBlocker> CloseBlockers(TableCloseFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        if (State == TableState.Closed)
        {
            return [new TableCloseBlocker(JudgingError.TableClosed, [])];
        }

        var blockers = new List<TableCloseBlocker>();

        var missingBlindCodes = MissingBlindCodes(facts);
        if (missingBlindCodes.Count > 0)
        {
            blockers.Add(new TableCloseBlocker(JudgingError.EvaluationsIncomplete, missingBlindCodes));
            if (OrderFixedByJudgeId is null)
            {
                blockers.Add(new TableCloseBlocker(JudgingError.OrderNotFixed, []));
            }
        }

        if (facts.OpenDiscrepancyEntryIds.Count > 0)
        {
            blockers.Add(new TableCloseBlocker(
                JudgingError.DiscrepancyOpen, facts.OpenDiscrepancyEntryIds.Select(id => facts.BlindCodeByEntryId[id]).ToList()));
        }

        return blockers;
    }

    /// <summary>
    /// Closes the table (FR-033, terminal): every active judge must have submitted every sample (the missing ones are reported by
    /// blind code, in sample order, once per sample), and no discrepancy may be open (FR-032). Reported in that order, after the
    /// already-closed check.
    /// </summary>
    public void Close(TableCloseFacts facts, DateTimeOffset closedAt)
    {
        ArgumentNullException.ThrowIfNull(facts);

        EnsureNotClosed();

        var blockers = CloseBlockers(facts);
        if (blockers.Count > 0)
        {
            throw blockers[0].ToException();
        }

        State = TableState.Closed;
        ClosedAt = closedAt;
        Raise(new TableClosed(CompetitionId, Id, facts.ConsolidatedScores ?? []));
    }

    /// <summary>True only when <paramref name="submitted"/> has no duplicates and is exactly the same set as
    /// <paramref name="currentSampleIds"/> (same count, same elements). The wire validator checks the same rule before the lock.</summary>
    public static bool IsExactPermutation(IReadOnlyList<Guid> submitted, IReadOnlyCollection<Guid> currentSampleIds)
    {
        ArgumentNullException.ThrowIfNull(submitted);
        ArgumentNullException.ThrowIfNull(currentSampleIds);

        if (submitted.Count != currentSampleIds.Count)
        {
            return false;
        }

        var distinctSubmitted = new HashSet<Guid>(submitted);
        return distinctSubmitted.Count == submitted.Count && distinctSubmitted.SetEquals(currentSampleIds);
    }

    private static List<string> MissingBlindCodes(TableCloseFacts facts)
    {
        var submitted = facts.SubmittedPairs as ISet<(Guid, Guid)> ?? new HashSet<(Guid, Guid)>(facts.SubmittedPairs);
        var missing = new List<string>();

        foreach (var beerEntryId in facts.SampleBeerEntryIds)
        {
            var everyActiveJudgeEvaluatedIt = facts.ActiveJudgeIds.All(judgeId => submitted.Contains((judgeId, beerEntryId)));
            if (!everyActiveJudgeEvaluatedIt)
            {
                missing.Add(facts.BlindCodeByEntryId[beerEntryId]);
            }
        }

        return missing;
    }
}
