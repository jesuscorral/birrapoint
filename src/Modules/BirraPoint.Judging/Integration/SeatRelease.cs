using BirraPoint.Common.Persistence;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Integration;

/// <summary>Judging's implementation of <see cref="ISeatRelease"/>. The rows are deleted as when the organizer takes them off
/// the table; tables, order and the other seats stay.</summary>
internal sealed class SeatRelease(JudgingDbContext dbContext, SharedTransaction sharedTransaction) : ISeatRelease
{
    public async Task ReleaseAsync(
        Guid competitionId, Guid? judgeId, IReadOnlyCollection<Guid> beerEntryIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(beerEntryIds);
        sharedTransaction.Enlist(dbContext);

        var tables = dbContext.TastingTables.Where(t => t.CompetitionId == competitionId).Select(t => t.Id);
        if (judgeId is { } judge)
        {
            await dbContext.TableJudges
                .Where(tj => tj.JudgeId == judge && tables.Contains(tj.TastingTableId))
                .ExecuteDeleteAsync(cancellationToken);
        }

        if (beerEntryIds.Count > 0)
        {
            await dbContext.TableSamples
                .Where(ts => beerEntryIds.Contains(ts.BeerEntryId) && tables.Contains(ts.TastingTableId))
                .ExecuteDeleteAsync(cancellationToken);
        }
    }
}
