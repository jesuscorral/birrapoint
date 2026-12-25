using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Integration;

/// <summary>Judging's implementation of <see cref="IJudgeSeats"/>: reads persisted seats only.</summary>
internal sealed class JudgeSeats(JudgingDbContext dbContext) : IJudgeSeats
{
    public async Task<IReadOnlyList<JudgeSeat>> GetSeatedTablesAsync(
        Guid competitionId, Guid judgeId, CancellationToken cancellationToken = default) =>
        await dbContext.TastingTables
            .AsNoTracking()
            .Where(t => t.CompetitionId == competitionId
                && dbContext.TableJudges.Any(tj => tj.TastingTableId == t.Id && tj.JudgeId == judgeId && tj.RemovedAt == null))
            .OrderBy(t => t.Name)
            .Select(t => new JudgeSeat(t.Id, t.Name))
            .ToListAsync(cancellationToken);
}
