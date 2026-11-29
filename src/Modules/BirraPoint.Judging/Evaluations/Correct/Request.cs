using BirraPoint.Common.Modules;
using BirraPoint.Contracts.Judging.Dtos;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Evaluations.Shared;
using BirraPoint.Judging.Evaluations.Shared.Dtos;
using BuildingBlocks.Audit;
using BuildingBlocks.Identity;
using BuildingBlocks.Messaging;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Evaluations.Correct;

/// <summary>PUT /competitions/{id}/evaluations/{evaluationId} (contracts/rest-api.md §Monitoring &amp;
/// audit, FR-035). Returns null when the evaluation doesn't exist or belongs to a
/// competition not owned by the caller — the endpoint maps that to a plain 404, never leaking
/// existence. Allowed regardless of table state (the whole point is correcting a closed table's
/// evaluation) — organizer-only, no table-state gate here.</summary>
internal sealed record Request(
    Guid CompetitionId, Guid EvaluationId, EvaluationScoresDto Scores, EvaluationCommentsDto Comments,
    EvaluationDescriptorsDto? Descriptors, string? Feedback)
    : ICommand<Response?>;

/// <summary>
/// Same score caps (FR-023/FR-024) and comment-length rule (FR-025) as
/// the Submit validator, sourced from the same SubmitEvaluationRules constants so the
/// two boundaries can never drift apart — duplicated rather than shared because the two commands
/// have unrelated shapes (this one also carries CompetitionId/EvaluationId).
/// </summary>
internal sealed class Validator : AbstractValidator<Request>
{
    public Validator()
    {
        RuleFor(c => c.Scores).NotNull();
        RuleFor(c => c.Comments).NotNull();

        When(c => c.Scores is not null, () =>
        {
            RuleFor(c => c.Scores.Aroma).InclusiveBetween(0, SubmitEvaluationRules.AromaMax);
            RuleFor(c => c.Scores.Appearance).InclusiveBetween(0, SubmitEvaluationRules.AppearanceMax);
            RuleFor(c => c.Scores.Flavor).InclusiveBetween(0, SubmitEvaluationRules.FlavorMax);
            RuleFor(c => c.Scores.Mouthfeel).InclusiveBetween(0, SubmitEvaluationRules.MouthfeelMax);
            RuleFor(c => c.Scores.Overall).InclusiveBetween(0, SubmitEvaluationRules.OverallMax);
        });

        When(c => c.Comments is not null, () =>
        {
            RuleFor(c => c.Comments.Aroma).NotEmpty().MinimumLength(SubmitEvaluationRules.MinCommentLength);
            RuleFor(c => c.Comments.Appearance).NotEmpty().MinimumLength(SubmitEvaluationRules.MinCommentLength);
            RuleFor(c => c.Comments.Flavor).NotEmpty().MinimumLength(SubmitEvaluationRules.MinCommentLength);
            RuleFor(c => c.Comments.Mouthfeel).NotEmpty().MinimumLength(SubmitEvaluationRules.MinCommentLength);
            RuleFor(c => c.Comments.Overall).NotEmpty().MinimumLength(SubmitEvaluationRules.MinCommentLength);
        });

        RuleFor(c => c.Descriptors!).SetValidator(new EvaluationDescriptorsDtoValidator()).When(c => c.Descriptors is not null);
        RuleFor(c => c.Feedback).MaximumLength(4000);
    }
}
