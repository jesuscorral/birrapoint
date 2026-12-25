using BirraPoint.Common.Realtime;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Integration;

/// <summary>
/// FR-082: after which beers a judge owns changed, finds the tables where the judge is seated and now owns a sample (FR-017)
/// and tells the competition's organizers. Nothing is unseated: the organizer fixes the table. Reads current state, so
/// a repeated or late event gives the same answer, and a judge or competition that no longer exists gives no alert.
/// </summary>
internal sealed class JudgeConflictAlerts(
    JudgingDbContext dbContext, IConflictOfInterestChecker conflictChecker, IJudgeDirectory judgeDirectory, IEventPublisher eventPublisher)
{
    public async Task<IReadOnlyList<JudgeConflictAlert>> FindAsync(Guid competitionId, Guid judgeId, CancellationToken cancellationToken)
    {
        var ownedByJudge = await conflictChecker.GetEntriesOwnedByJudgesAsync(competitionId, [judgeId], cancellationToken);
        if (!ownedByJudge.TryGetValue(judgeId, out var ownedEntryIds) || ownedEntryIds.Count == 0)
        {
            return [];
        }

        var ownedIds = ownedEntryIds.ToList();
        var conflicts = await dbContext.TableJudges
            .AsNoTracking()
            .Where(tj => tj.JudgeId == judgeId && tj.RemovedAt == null)
            .Join(dbContext.TastingTables.Where(t => t.CompetitionId == competitionId), tj => tj.TastingTableId, t => t.Id, (tj, t) => t.Id)
            .Join(dbContext.TableSamples, tableId => tableId, ts => ts.TastingTableId, (tableId, ts) => new { TableId = tableId, ts.BeerEntryId })
            .Where(x => ownedIds.Contains(x.BeerEntryId))
            .ToListAsync(cancellationToken);
        if (conflicts.Count == 0)
        {
            return [];
        }

        var displayNames = await judgeDirectory.GetDisplayNamesAsync([judgeId], cancellationToken);
        if (!displayNames.TryGetValue(judgeId, out var judgeDisplayName))
        {
            return [];
        }

        return
        [
            .. conflicts
                .GroupBy(x => x.TableId)
                .Select(g => new JudgeConflictAlert(
                    competitionId, g.Key, judgeId, judgeDisplayName, g.Select(x => x.BeerEntryId).Distinct().ToList())),
        ];
    }

    /// <summary>Pushes the alerts to the organizers; call it only once the unit of work committed (FR-084).</summary>
    public async Task PushAsync(IReadOnlyList<JudgeConflictAlert> alerts)
    {
        foreach (var alert in alerts)
        {
            await eventPublisher.PublishToOrganizersAsync(
                alert.CompetitionId,
                CompetitionEvents.JudgeConflictDetected,
                new { tableId = alert.TableId, judgeId = alert.JudgeId, judgeDisplayName = alert.JudgeDisplayName, beerEntryIds = alert.BeerEntryIds },
                CancellationToken.None);
        }
    }
}

internal sealed record JudgeConflictAlert(
    Guid CompetitionId, Guid TableId, Guid JudgeId, string JudgeDisplayName, IReadOnlyList<Guid> BeerEntryIds);
