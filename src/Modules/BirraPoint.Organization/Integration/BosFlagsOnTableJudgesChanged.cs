using BirraPoint.Contracts.Judging.IntegrationEvents;
using BirraPoint.Contracts.Organization;

namespace BirraPoint.Organization.Integration;

/// <summary>
/// FR-018, competition-wide: when a table's judge set changes, recomputes the flag of every entry owned by an
/// added or removed judge against current engagement. Stages the changes on the module's context and leaves the
/// unit of work to the caller (the consumer's transaction). Order-insensitive and idempotent (FR-079): a late or
/// repeated event converges to the same flags, and a competition or entries that no longer exist leave nothing to do.
/// </summary>
internal sealed class BosFlagsOnTableJudgesChanged(IConflictOfInterestChecker conflictChecker, BosFlagRecalculator recalculator)
{
    public async Task ApplyAsync(TableJudgesChanged message, CancellationToken cancellationToken)
    {
        var judgeIds = message.AddedJudgeIds.Concat(message.RemovedJudgeIds).Distinct().ToList();
        if (judgeIds.Count == 0)
        {
            return;
        }

        var owned = await conflictChecker.GetEntriesOwnedByJudgesAsync(message.CompetitionId, judgeIds, cancellationToken);
        var entryIds = owned.Values.SelectMany(entries => entries).ToHashSet();

        await recalculator.RecalculateAsync(message.CompetitionId, entryIds, cancellationToken);
    }
}
