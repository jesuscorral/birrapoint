using BirraPoint.Contracts.Judging;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Evaluations.Shared.Dtos;
using BirraPoint.Judging.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Monitoring.GetEntryEvaluations;

internal sealed class Handler(
    JudgingDbContext dbContext, ICurrentUser currentUser, ICompetitionAccess competitionAccess, IStoredEvaluations storedEvaluations,
    IEntryDirectory entryDirectory)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        if (await competitionAccess.GetOwnedAsync(request.CompetitionId, currentUser.Sub, cancellationToken) is null)
        {
            return null;
        }

        var entry = (await entryDirectory.GetSamplesAsync([request.EntryId], cancellationToken)).GetValueOrDefault(request.EntryId);
        if (entry is null || entry.CompetitionId != request.CompetitionId)
        {
            return null;
        }

        var tableAssignment = await dbContext.TableSamples
            .AsNoTracking()
            .Where(ts => ts.BeerEntryId == request.EntryId)
            .Join(dbContext.TastingTables.AsNoTracking(), ts => ts.TastingTableId, t => t.Id, (ts, t) => new { t.Id, t.State })
            .SingleOrDefaultAsync(cancellationToken);
        if (tableAssignment is null)
        {
            return null;
        }

        var evaluations = (await storedEvaluations.GetByEntriesAsync([request.EntryId], cancellationToken))[request.EntryId];

        var removedJudges = await dbContext.TableJudges
            .AsNoTracking()
            .Where(tj => tj.TastingTableId == tableAssignment.Id && tj.RemovedAt != null)
            .Select(tj => tj.JudgeId)
            .ToListAsync(cancellationToken);

        var items = evaluations
            .Select(ev => new EvaluationAuditItemDto(
                ev.JudgeDisplayName,
                removedJudges.Contains(ev.JudgeId),
                new EvaluationScoresDto(ev.AromaScore, ev.AppearanceScore, ev.FlavorScore, ev.MouthfeelScore, ev.OverallScore),
                new EvaluationCommentsDto(
                    ev.AromaComment, ev.AppearanceComment, ev.FlavorComment, ev.MouthfeelComment, ev.OverallComment),
                ev.Total,
                ev.Status,
                ev.Descriptors,
                ev.Feedback))
            .ToList();

        decimal? consolidatedMean = null;
        if (tableAssignment.State == TableState.Closed)
        {
            consolidatedMean = Evaluation.ConsolidatedMean(evaluations.Select(x => x.Total).ToList());
        }

        return new Response(entry.BlindCode, items, consolidatedMean);
    }
}
