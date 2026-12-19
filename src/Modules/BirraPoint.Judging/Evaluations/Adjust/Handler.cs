using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Evaluations.Shared;
using BirraPoint.Judging.Persistence;
using BirraPoint.Judging.TastingOrder.Shared;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Evaluations.Adjust;

internal sealed class Handler(
    JudgingDbContext dbContext, IJudgeDirectory judgeDirectory,
    JudgeTableAccess judgeTableAccess, DiscrepancyViewBuilder discrepancyViewBuilder)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        var judges = await judgeDirectory.GetSignedInJudgesAsync(cancellationToken);
        var judgeId = await judgeTableAccess.FindActiveMembershipAsync(judges, request.TableId, cancellationToken);
        if (judgeId is null)
        {
            return null;
        }

        var evaluation = await dbContext.Evaluations
            .SingleOrDefaultAsync(
                e => e.Id == request.EvaluationId && e.JudgeId == judgeId && e.TastingTableId == request.TableId,
                cancellationToken);
        if (evaluation is null)
        {
            return null;
        }

        // data-model.md: "UPDATE: only while an open DiscrepancyAlert covers this evaluation's
        // (table, entry) and the judge is involved" — the aggregate re-derives the CURRENT involved set (before
        // applying the edit) from every judge's total rather than trusting DiscrepancyAlert.Status alone, since
        // involvement is judge-specific (spec edge case, ≥3 judges) not just "an alert exists for this sample".
        var currentTotals = await dbContext.Evaluations
            .Where(e => e.TastingTableId == request.TableId && e.BeerEntryId == evaluation.BeerEntryId)
            .ToDictionaryAsync(e => e.JudgeId, e => e.Total, cancellationToken);

        evaluation.Adjust(
            new EvaluationScores(request.Scores.Aroma, request.Scores.Appearance, request.Scores.Flavor, request.Scores.Mouthfeel, request.Scores.Overall),
            new EvaluationComments(request.Comments.Aroma, request.Comments.Appearance, request.Comments.Flavor, request.Comments.Mouthfeel, request.Comments.Overall),
            currentTotals);

        await dbContext.SaveChangesAsync(cancellationToken);

        var outcome = await DiscrepancyReconciler.ReconcileAndSaveAsync(
            dbContext, request.TableId, evaluation.BeerEntryId, cancellationToken);

        // Discrepancy pushes come from the domain-event handler after the commit (FR-131).

        // The response body's `discrepancy` field reflects the ACTING
        // judge's own situation — mirrors GET .../discrepancies' "involving the caller" semantics.
        // An adjustment can resolve the acting judge's own involvement while other judges at this
        // table remain divergent among themselves; the acting judge's response must not carry a
        // discrepancy they're no longer part of.
        var discrepancy = outcome.InvolvedJudgeIds.Contains(judgeId.Value)
            ? await discrepancyViewBuilder.BuildAsync(outcome.AlertId!.Value, request.TableId, evaluation.BeerEntryId, judgeId.Value, cancellationToken)
            : null;

        return new Response(evaluation.Id, evaluation.Status.ToString(), evaluation.Total, discrepancy);
    }
}
