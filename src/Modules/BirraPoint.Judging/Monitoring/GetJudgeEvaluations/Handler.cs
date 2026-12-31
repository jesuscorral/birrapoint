using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Evaluations.Shared;
using BirraPoint.Judging.Evaluations.Shared.Dtos;
using BirraPoint.Judging.Monitoring.Shared;
using BirraPoint.Judging.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Monitoring.GetJudgeEvaluations;

internal sealed class Handler(
    JudgingDbContext dbContext, ICurrentUser currentUser, ICompetitionAccess competitionAccess, IJudgeDirectory judgeDirectory,
    TableSamplesReader samplesReader)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        if (await competitionAccess.GetOwnedAsync(request.CompetitionId, currentUser.Sub, cancellationToken) is null)
        {
            return null;
        }

        var seat = await dbContext.TableJudges
            .AsNoTracking()
            .Where(tj => tj.TastingTableId == request.TableId && tj.JudgeId == request.JudgeId)
            .Join(
                dbContext.TastingTables.AsNoTracking().Where(t => t.CompetitionId == request.CompetitionId),
                tj => tj.TastingTableId, t => t.Id,
                (tj, t) => new { t.Name, t.State, Removed = tj.RemovedAt != null })
            .SingleOrDefaultAsync(cancellationToken);
        if (seat is null)
        {
            return null;
        }

        var names = await judgeDirectory.GetDisplayNamesAsync([request.JudgeId], cancellationToken);
        if (!names.TryGetValue(request.JudgeId, out var displayName))
        {
            return null;
        }

        var evaluations = await dbContext.Evaluations
            .AsNoTracking()
            .Where(e => e.TastingTableId == request.TableId && e.JudgeId == request.JudgeId)
            .ToDictionaryAsync(e => e.BeerEntryId, cancellationToken);
        var samples = (await samplesReader.ReadAsync([request.TableId], cancellationToken))[request.TableId];

        return new Response(
            request.TableId, seat.Name, seat.State.ToString(), new JudgeDto(request.JudgeId, displayName, seat.Removed),
            [.. samples.Select(s => new JudgeSampleEvaluationDto(
                s.BeerEntryId, s.BlindCode, s.StyleCode, s.StyleName, s.SequenceOrder,
                evaluations.TryGetValue(s.BeerEntryId, out var evaluation) ? ToDto(evaluation) : null))]);
    }

    private static JudgeEvaluationDto ToDto(Evaluation evaluation) => new(
        new EvaluationScoresDto(
            evaluation.AromaScore, evaluation.AppearanceScore, evaluation.FlavorScore, evaluation.MouthfeelScore, evaluation.OverallScore),
        new EvaluationCommentsDto(
            evaluation.AromaComment, evaluation.AppearanceComment, evaluation.FlavorComment, evaluation.MouthfeelComment,
            evaluation.OverallComment),
        evaluation.Total,
        evaluation.Status.ToString(),
        EvaluationDescriptorsSerializer.Deserialize(evaluation.DescriptorsJson),
        evaluation.FeedbackComment,
        evaluation.SubmittedAt);
}
