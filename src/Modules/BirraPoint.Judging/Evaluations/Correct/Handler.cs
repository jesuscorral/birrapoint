using BirraPoint.Common.Messaging;
using BirraPoint.Contracts.Judging.IntegrationEvents;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Evaluations.Shared;
using BirraPoint.Judging.Persistence;
using BuildingBlocks.Audit;
using BuildingBlocks.Identity;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Evaluations.Correct;

internal sealed class Handler(JudgingDbContext dbContext, ICurrentUser currentUser, ICompetitionAccess competitionAccess, IAuditWriter auditWriter,
    IOutboxPublisher integrationEvents)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        var competition = await competitionAccess.GetOwnedAsync(request.CompetitionId, currentUser.Sub, cancellationToken);
        if (competition is null)
        {
            return null;
        }

        // Scoped through TastingTable.CompetitionId (Evaluation has no CompetitionId of its own) —
        // this also prevents an evaluation id from a different competition being addressed via a
        // route that happens to name a competition the caller does own.
        var evaluation = await dbContext.Evaluations
            .Where(e => e.Id == request.EvaluationId)
            .Join(dbContext.TastingTables, e => e.TastingTableId, t => t.Id, (e, t) => new { Evaluation = e, t.CompetitionId })
            .Where(x => x.CompetitionId == request.CompetitionId)
            .Select(x => x.Evaluation)
            .SingleOrDefaultAsync(cancellationToken);

        if (evaluation is null)
        {
            return null;
        }

        var before = new
        {
            evaluation.AromaScore,
            evaluation.AppearanceScore,
            evaluation.FlavorScore,
            evaluation.MouthfeelScore,
            evaluation.OverallScore,
            evaluation.AromaComment,
            evaluation.AppearanceComment,
            evaluation.FlavorComment,
            evaluation.MouthfeelComment,
            evaluation.OverallComment,
            evaluation.DescriptorsJson,
            evaluation.FeedbackComment,
        };

        // Descriptors/Feedback are optional on this request — an organizer correcting just the five scores
        // must not silently wipe the judge's tasting descriptors/feedback by omitting fields the
        // contract never required them to resend. The aggregate only overwrites what the caller actually sent.
        evaluation.Correct(
            new EvaluationScores(request.Scores.Aroma, request.Scores.Appearance, request.Scores.Flavor, request.Scores.Mouthfeel, request.Scores.Overall),
            new EvaluationComments(request.Comments.Aroma, request.Comments.Appearance, request.Comments.Flavor, request.Comments.Mouthfeel, request.Comments.Overall),
            request.Descriptors is null ? null : EvaluationDescriptorsSerializer.Serialize(request.Descriptors),
            request.Feedback);

        var after = new
        {
            evaluation.AromaScore,
            evaluation.AppearanceScore,
            evaluation.FlavorScore,
            evaluation.MouthfeelScore,
            evaluation.OverallScore,
            evaluation.AromaComment,
            evaluation.AppearanceComment,
            evaluation.FlavorComment,
            evaluation.MouthfeelComment,
            evaluation.OverallComment,
            evaluation.DescriptorsJson,
            evaluation.FeedbackComment,
        };

        // Audit stages via the change tracker (does not call SaveChanges) — must run before our own
        // SaveChangesAsync so both commit in the same transaction (mirrors ChangeCompetitionStateCommand.cs/FR-035).
        auditWriter.Record("EvaluationCorrected", nameof(Evaluation), evaluation.Id.ToString(), before, after);

        // Once results were generated for a finalized competition they would go stale: the event, staged with the
        // correction, makes Publication refresh them (FR-083).
        if (competition.State == CompetitionState.Finalized)
        {
            await integrationEvents.PublishAsync(
                new EvaluationCorrected(request.CompetitionId, evaluation.BeerEntryId, evaluation.Id), cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        // evaluation.Total is a DB-computed generated column; EF/Npgsql refreshes it as part of the
        // SaveChangesAsync above (same pattern Evaluations/Submit/Handler.cs relies on) — no manual reload.
        var totals = await dbContext.Evaluations
            .Where(e => e.TastingTableId == evaluation.TastingTableId && e.BeerEntryId == evaluation.BeerEntryId)
            .Select(e => e.Total)
            .ToListAsync(cancellationToken);

        var consolidatedMean = Evaluation.ConsolidatedMean(totals);

        return new Response(evaluation.Id, evaluation.Total, consolidatedMean);
    }
}
