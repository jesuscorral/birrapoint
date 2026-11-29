using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Evaluations.Shared;
using BirraPoint.Judging.Evaluations.Shared.Dtos;
using BirraPoint.Judging.Persistence;
using BirraPoint.Judging.TastingOrder.Shared;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Evaluations.GetMyDiscrepancies;

internal sealed class Handler(JudgingDbContext dbContext, IJudgeDirectory judgeDirectory, JudgeTableAccess judgeTableAccess, DiscrepancyViewBuilder discrepancyViewBuilder)
    : IRequestHandler<Request, IReadOnlyList<DiscrepancyView>?>
{
    public async Task<IReadOnlyList<DiscrepancyView>?> Handle(Request request, CancellationToken cancellationToken)
    {
        var judges = await judgeDirectory.GetSignedInJudgesAsync(cancellationToken);
        var judgeId = await judgeTableAccess.FindActiveMembershipAsync(judges, request.TableId, cancellationToken);
        if (judgeId is null)
        {
            return null;
        }

        var openAlerts = await dbContext.DiscrepancyAlerts
            .AsNoTracking()
            .Where(a => a.TastingTableId == request.TableId && a.Status == DiscrepancyStatus.Open)
            .Select(a => new { a.Id, a.BeerEntryId })
            .ToListAsync(cancellationToken);

        var alertEntryIds = openAlerts.Select(a => a.BeerEntryId).ToList();
        var totalsByEntryId = (await dbContext.Evaluations
                .AsNoTracking()
                .Where(e => e.TastingTableId == request.TableId && alertEntryIds.Contains(e.BeerEntryId))
                .Select(e => new { e.BeerEntryId, e.JudgeId, e.Total })
                .ToListAsync(cancellationToken))
            .GroupBy(e => e.BeerEntryId)
            .ToDictionary(g => g.Key, g => (IReadOnlyDictionary<Guid, int>)g.ToDictionary(e => e.JudgeId, e => e.Total));

        var involvingCaller = openAlerts
            .Where(alert => DiscrepancyRules
                .ComputeInvolvedJudgeIds(totalsByEntryId.GetValueOrDefault(alert.BeerEntryId) ?? new Dictionary<Guid, int>())
                .Contains(judgeId.Value))
            .Select(alert => (alert.Id, alert.BeerEntryId))
            .ToList();

        return await discrepancyViewBuilder.BuildManyAsync(request.TableId, involvingCaller, judgeId.Value, cancellationToken);
    }
}
