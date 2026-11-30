using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Evaluations.Shared.Dtos;
using BirraPoint.Judging.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Evaluations.Shared;

/// <summary>Builds the judge-facing view of alerts' totals — used both by the response of the slice that
/// raised/kept one open (SubmitEvaluation, AdjustEvaluation) and by GetMyDiscrepancies. Constant number of
/// queries whatever the alert count.</summary>
internal sealed class DiscrepancyViewBuilder(JudgingDbContext dbContext, IJudgeDirectory judgeDirectory, IEntryDirectory entryDirectory)
{
    public async Task<DiscrepancyView> BuildAsync(
        Guid alertId, Guid tableId, Guid beerEntryId, Guid callerJudgeId, CancellationToken cancellationToken) =>
        (await BuildManyAsync(tableId, [(alertId, beerEntryId)], callerJudgeId, cancellationToken))
        .Single();

    /// <summary>One view per alert, in the given order.</summary>
    public async Task<IReadOnlyList<DiscrepancyView>> BuildManyAsync(
        Guid tableId,
        IReadOnlyList<(Guid AlertId, Guid BeerEntryId)> alerts,
        Guid callerJudgeId,
        CancellationToken cancellationToken)
    {
        if (alerts.Count == 0)
        {
            return [];
        }

        var entryIds = alerts.Select(a => a.BeerEntryId).Distinct().ToList();
        var samples = await entryDirectory.GetSamplesAsync(entryIds, cancellationToken);

        var evaluations = await dbContext.Evaluations
            .AsNoTracking()
            .Where(e => e.TastingTableId == tableId && entryIds.Contains(e.BeerEntryId))
            .Select(e => new { e.Id, e.Total, e.JudgeId, e.BeerEntryId })
            .ToListAsync(cancellationToken);

        var judgeNames = await judgeDirectory.GetDisplayNamesAsync(
            evaluations.Select(e => e.JudgeId).Distinct().ToList(), cancellationToken);

        return alerts
            .Select(alert => new DiscrepancyView(
                alert.AlertId,
                samples[alert.BeerEntryId].BlindCode,
                evaluations
                    .Where(e => e.BeerEntryId == alert.BeerEntryId && judgeNames.ContainsKey(e.JudgeId))
                    .Select(e => new DiscrepancyTotalDto(judgeNames[e.JudgeId], e.Total, e.JudgeId == callerJudgeId, e.Id))
                    .ToList()))
            .ToList();
    }
}
