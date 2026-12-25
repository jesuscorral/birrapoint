using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Integration;

/// <summary>
/// Recomputes <c>NotValidForBos</c> (FR-018, FR-226) for entries of one competition from current state: set while an
/// accepted judge owns or collaborated on the entry, seated or not. Stages the changes on the shared DbContext; the
/// caller owns the unit of work. Reads persisted judges, so a caller that just changed them must have saved first, and
/// must hold the competition lock (<see cref="CompetitionLocks"/>).
/// </summary>
internal sealed class BosFlagRecalculator(OrganizationDbContext dbContext, IConflictOfInterestChecker conflictChecker)
{
    /// <summary>The entries the given judges own or collaborated on.</summary>
    public async Task RecalculateForJudgesAsync(
        Guid competitionId, IReadOnlyCollection<Guid> judgeIds, CancellationToken cancellationToken)
    {
        var owned = await conflictChecker.GetEntriesOwnedByJudgesAsync(competitionId, judgeIds, cancellationToken);
        await RecalculateAsync(competitionId, owned.Values.SelectMany(entries => entries).ToHashSet(), cancellationToken);
    }

    public async Task RecalculateAsync(
        Guid competitionId, IReadOnlyCollection<Guid> entryIds, CancellationToken cancellationToken)
    {
        if (entryIds.Count == 0)
        {
            return;
        }

        var coOwnersByEntryId = await conflictChecker.GetCoOwnerJudgesAsync(competitionId, entryIds, cancellationToken);

        var ids = coOwnersByEntryId.Keys.ToList();
        var entries = await dbContext.BeerEntries
            .Where(e => e.CompetitionId == competitionId && ids.Contains(e.Id))
            .ToListAsync(cancellationToken);
        foreach (var entry in entries)
        {
            entry.NotValidForBos = coOwnersByEntryId[entry.Id].Count > 0;
        }
    }
}
