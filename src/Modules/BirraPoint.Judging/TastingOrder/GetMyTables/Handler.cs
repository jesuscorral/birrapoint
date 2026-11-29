using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Persistence;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.TastingOrder.GetMyTables;

internal sealed class Handler(JudgingDbContext dbContext, IJudgeDirectory judgeDirectory, ICompetitionAccess competitionAccess)
    : IRequestHandler<Request, IReadOnlyList<Response>>
{
    public async Task<IReadOnlyList<Response>> Handle(Request request, CancellationToken cancellationToken)
    {
        var judges = await judgeDirectory.GetSignedInJudgesAsync(cancellationToken);
        if (judges.Count == 0)
        {
            return [];
        }

        var judgeIds = judges.Select(j => j.Id).ToList();

        var tables = await dbContext.TableJudges
            .AsNoTracking()
            .Where(tj => tj.RemovedAt == null && judgeIds.Contains(tj.JudgeId))
            .Join(dbContext.TastingTables.AsNoTracking(), tj => tj.TastingTableId, t => t.Id, (_, t) => t)
            .OrderBy(t => t.Name)
            .Select(t => new { t.Id, t.Name, t.CompetitionId, t.State, t.OrderFixedByJudgeId })
            .ToListAsync(cancellationToken);

        var states = await competitionAccess.GetStatesAsync(
            tables.Select(t => t.CompetitionId).Distinct().ToList(), cancellationToken);

        var rows = tables
            .Where(t => states.TryGetValue(t.CompetitionId, out var state) && state != CompetitionState.Draft)
            .Select(t => new { Table = t, State = states[t.CompetitionId] })
            .ToList();

        var fixerIds = rows
            .Where(r => r.Table.OrderFixedByJudgeId != null)
            .Select(r => r.Table.OrderFixedByJudgeId!.Value)
            .Distinct()
            .ToList();

        var fixerNames = await judgeDirectory.GetDisplayNamesAsync(fixerIds, cancellationToken);

        return rows
            .Select(r => new Response(
                r.Table.Id,
                r.Table.Name,
                r.State.ToString(),
                r.Table.State.ToString(),
                r.Table.OrderFixedByJudgeId != null,
                r.Table.OrderFixedByJudgeId is { } fixerId ? fixerNames.GetValueOrDefault(fixerId) : null))
            .ToList();
    }
}
