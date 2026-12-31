using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Monitoring.Shared;
using BirraPoint.Judging.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Monitoring.GetProgress;

internal sealed class Handler(
    JudgingDbContext dbContext, ICurrentUser currentUser, ICompetitionAccess competitionAccess, TableProgressReader progressReader)
    : IRequestHandler<Request, IReadOnlyList<Response>?>
{
    public async Task<IReadOnlyList<Response>?> Handle(Request request, CancellationToken cancellationToken)
    {
        if (await competitionAccess.GetOwnedAsync(request.CompetitionId, currentUser.Sub, cancellationToken) is null)
        {
            return null;
        }

        var tables = await dbContext.TastingTables
            .AsNoTracking()
            .Where(t => t.CompetitionId == request.CompetitionId)
            .Select(t => new { t.Id, t.Name, t.State })
            .ToListAsync(cancellationToken);

        var progress = await progressReader.ReadAsync([.. tables.Select(t => t.Id)], cancellationToken);

        return tables
            .Select(table =>
            {
                var (completed, expected, percent, samples) = progress[table.Id];
                return new Response(table.Id, table.Name, table.State.ToString(), completed, expected, percent, samples);
            })
            .OrderBy(r => r.Name, StringComparer.CurrentCulture)
            .ToList();
    }
}
