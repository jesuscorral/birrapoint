using BirraPoint.Common.Messaging;
using BirraPoint.Contracts.Judging.IntegrationEvents;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Errors;
using BirraPoint.Judging.Persistence;

namespace BirraPoint.Judging.Tables.Shared;

internal static class TableAssignmentApplier
{
    /// <summary>Validates COI, stages the table's judge/sample diff on <paramref name="dbContext"/> and
    /// stages <see cref="TableJudgesChanged"/> in the shared messaging outbox so Organization recomputes the competition-wide
    /// BOS flags after delivery (FR-018). Does not save: the calling handler owns the unit of work and calls SaveChangesAsync.
    /// Throws ConflictOfInterest before staging anything. Returns the entries owned by added judges
    /// (now not valid for BOS).</summary>
    public static async Task<IReadOnlyList<Guid>> ApplyAsync(
        JudgingDbContext dbContext,
        IConflictOfInterestChecker conflictChecker,
        IOutboxPublisher integrationEvents,
        TastingTable table,
        IReadOnlyList<Guid> judgeIds,
        IReadOnlyList<Guid> beerEntryIds,
        CancellationToken cancellationToken)
    {
        var judgeIdSet = judgeIds.ToHashSet();

        var conflicts = await conflictChecker.FindConflictsAsync(
            table.CompetitionId, judgeIdSet, beerEntryIds, cancellationToken);
        if (conflicts.Count > 0)
        {
            throw new JudgingException(
                JudgingError.ConflictOfInterest,
                "One or more judges have a conflict of interest with the beers assigned to this table.",
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["conflicts"] = conflicts
                        .Select(c => new Dictionary<string, object?>(StringComparer.Ordinal) { ["judgeId"] = c.JudgeId, ["beerEntryIds"] = c.BeerEntryIds })
                        .ToList(),
                });
        }

        // The aggregate diffs the table's judges and samples; the rows that left its collections are deleted with the save.
        var change = table.Assign(judgeIds, beerEntryIds);
        dbContext.TableJudges.RemoveRange(change.RemovedJudges);
        dbContext.TableSamples.RemoveRange(change.RemovedSamples);

        // --- BOS flag/unflag, competition-wide (FR-018): Organization owns the flag and recomputes it when it
        // receives the event; the response only needs the entries the added judges own. ---
        var ownedEntriesByJudgeId = await conflictChecker.GetEntriesOwnedByJudgesAsync(
            table.CompetitionId, change.AddedJudgeIds.Union(change.RemovedJudgeIds).ToList(), cancellationToken);

        if (change.AddedJudgeIds.Count > 0 || change.RemovedJudgeIds.Count > 0)
        {
            await integrationEvents.PublishAsync(
                new TableJudgesChanged(table.CompetitionId, table.Id, change.AddedJudgeIds, change.RemovedJudgeIds), cancellationToken);
        }

        return EntriesOwnedByJudges(change.AddedJudgeIds, ownedEntriesByJudgeId).ToList();
    }

    /// <summary>Union of the entries owned (as participant or collaborator) by the given judges.</summary>
    private static HashSet<Guid> EntriesOwnedByJudges(
        IEnumerable<Guid> judgeIds, IReadOnlyDictionary<Guid, IReadOnlySet<Guid>> ownedEntriesByJudgeId)
    {
        var result = new HashSet<Guid>();

        foreach (var judgeId in judgeIds)
        {
            if (ownedEntriesByJudgeId.TryGetValue(judgeId, out var entries))
            {
                result.UnionWith(entries);
            }
        }

        return result;
    }
}
