using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Integration;

internal sealed class CompetitionFinalizationGuard(JudgingDbContext dbContext) : ICompetitionFinalizationGuard
{
    public async Task<IReadOnlyList<Guid>> GetOpenTableIdsAsync(Guid competitionId, CancellationToken cancellationToken = default) =>
        await dbContext.TastingTables
            .AsNoTracking()
            .Where(t => t.CompetitionId == competitionId && t.State != TableState.Closed)
            .Select(t => t.Id)
            .ToListAsync(cancellationToken);
}
