using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Monitoring.GetProgress;

internal sealed class Handler(JudgingDbContext dbContext, ICurrentUser currentUser, ICompetitionAccess competitionAccess)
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

        var tableIds = tables.Select(t => t.Id).ToList();

        // Three grouped queries (constant round trips regardless of table count) instead of a
        // per-table loop — this feeds a live dashboard
        // organizers reload during an active event, so cost shouldn't grow linearly with table count.
        var judgeCounts = await dbContext.TableJudges
            .AsNoTracking()
            .Where(tj => tableIds.Contains(tj.TastingTableId) && tj.RemovedAt == null)
            .GroupBy(tj => tj.TastingTableId)
            .Select(g => new { TableId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.TableId, x => x.Count, cancellationToken);

        var sampleCounts = await dbContext.TableSamples
            .AsNoTracking()
            .Where(ts => tableIds.Contains(ts.TastingTableId))
            .GroupBy(ts => ts.TastingTableId)
            .Select(g => new { TableId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.TableId, x => x.Count, cancellationToken);

        var evaluationCounts = await dbContext.Evaluations
            .AsNoTracking()
            .Where(e => tableIds.Contains(e.TastingTableId))
            .GroupBy(e => e.TastingTableId)
            .Select(g => new { TableId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.TableId, x => x.Count, cancellationToken);

        return tables
            .Select(table =>
            {
                var expected = judgeCounts.GetValueOrDefault(table.Id) * sampleCounts.GetValueOrDefault(table.Id);
                var completed = evaluationCounts.GetValueOrDefault(table.Id);
                var percent = expected == 0 ? 0 : (int)Math.Round(completed * 100.0 / expected, MidpointRounding.AwayFromZero);
                return new Response(table.Id, table.Name, table.State.ToString(), completed, expected, percent);
            })
            .OrderBy(r => r.Name, StringComparer.CurrentCulture)
            .ToList();
    }
}
