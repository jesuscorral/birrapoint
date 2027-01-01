using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Monitoring.Shared;
using BirraPoint.Judging.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Monitoring.GetTableProgress;

internal sealed class Handler(
    JudgingDbContext dbContext, ICurrentUser currentUser, ICompetitionAccess competitionAccess, IJudgeDirectory judgeDirectory,
    TableProgressReader progressReader)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        if (await competitionAccess.GetOwnedAsync(request.CompetitionId, currentUser.Sub, cancellationToken) is null)
        {
            return null;
        }

        var table = await dbContext.TastingTables
            .AsNoTracking()
            .Where(t => t.Id == request.TableId && t.CompetitionId == request.CompetitionId)
            .Select(t => new { t.Id, t.Name, t.State, OrderFixed = t.OrderFixedByJudgeId != null })
            .SingleOrDefaultAsync(cancellationToken);
        if (table is null)
        {
            return null;
        }

        var removedByJudge = await dbContext.TableJudges
            .AsNoTracking()
            .Where(tj => tj.TastingTableId == table.Id)
            .ToDictionaryAsync(tj => tj.JudgeId, tj => tj.RemovedAt != null, cancellationToken);

        var evaluations = await dbContext.Evaluations
            .AsNoTracking()
            .Where(e => e.TastingTableId == table.Id)
            .Select(e => new { e.JudgeId, e.BeerEntryId, e.Status, e.Total })
            .ToListAsync(cancellationToken);

        var alerts = await dbContext.DiscrepancyAlerts
            .AsNoTracking()
            .Where(a => a.TastingTableId == table.Id && a.Status == DiscrepancyStatus.Open)
            .Select(a => new { a.Id, a.BeerEntryId })
            .ToListAsync(cancellationToken);

        // Ordered by name by the directory; the stable sort only sends the removed ones to the end.
        var judges = (await judgeDirectory.GetSummariesAsync(removedByJudge.Keys, cancellationToken))
            .Select(j => new JudgeProgressDto(
                j.Id, j.DisplayName, removedByJudge[j.Id], evaluations.Count(e => e.JudgeId == j.Id)))
            .OrderBy(j => j.Removed)
            .ToList();
        var progress = (await progressReader.ReadAsync([table.Id], cancellationToken))[table.Id];

        var discrepancies = progress.Samples
            .Join(alerts, s => s.BeerEntryId, a => a.BeerEntryId, (sample, alert) =>
            {
                var totals = evaluations
                    .Where(e => e.BeerEntryId == sample.BeerEntryId && !removedByJudge.GetValueOrDefault(e.JudgeId, true))
                    .ToDictionary(e => e.JudgeId, e => e.Total);
                var involved = DiscrepancyAlert.ComputeInvolvedJudgeIds(totals);
                return new OpenDiscrepancyDto(
                    alert.Id, sample.BeerEntryId, sample.BlindCode,
                    [.. judges.Where(j => involved.Contains(j.JudgeId)).Select(j => new InvolvedJudgeDto(j.JudgeId, j.DisplayName, totals[j.JudgeId]))]);
            })
            .ToList();

        return new Response(
            table.Id, table.Name, table.State.ToString(), table.OrderFixed, progress.Completed, progress.Expected, progress.Percent,
            judges, progress.Samples,
            [.. evaluations.Select(e => new SubmittedEvaluationDto(e.JudgeId, e.BeerEntryId, e.Status.ToString(), e.Total))],
            discrepancies);
    }
}
