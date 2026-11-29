using BirraPoint.Common.Modules;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Evaluations.Shared.Dtos;
using FluentValidation;

namespace BirraPoint.Judging.Evaluations.Adjust;

/// <summary>PUT /me/tables/{tableId}/evaluations/{evaluationId} (contracts/rest-api.md §Judge
/// workspace, Clarification Q2). Returns null when the caller is not an active member of
/// this table, or when the evaluationId doesn't belong to one of the caller's own submissions at
/// this table — the endpoint maps that to a plain 404, never leaking whether it belongs to someone
/// else (same convention as the Submit and CloseTable slices).</summary>
internal sealed record Request(
    Guid TableId, Guid EvaluationId, EvaluationScoresDto Scores, EvaluationCommentsDto Comments)
    : ICommand<Response?>;

/// <summary>Same score caps (FR-023/FR-024) and comment-length rule (FR-025) as
/// the Submit/Correct validators, sourced from the same
/// Evaluation constants — duplicated rather than shared because each command has an
/// unrelated shape (this one also carries TableId/EvaluationId).</summary>
internal sealed class Validator : AbstractValidator<Request>
{
    public Validator()
    {
        RuleFor(c => c.Scores).NotNull();
        RuleFor(c => c.Comments).NotNull();

        When(c => c.Scores is not null, () =>
        {
            RuleFor(c => c.Scores.Aroma).InclusiveBetween(0, Evaluation.AromaMax);
            RuleFor(c => c.Scores.Appearance).InclusiveBetween(0, Evaluation.AppearanceMax);
            RuleFor(c => c.Scores.Flavor).InclusiveBetween(0, Evaluation.FlavorMax);
            RuleFor(c => c.Scores.Mouthfeel).InclusiveBetween(0, Evaluation.MouthfeelMax);
            RuleFor(c => c.Scores.Overall).InclusiveBetween(0, Evaluation.OverallMax);
        });

        When(c => c.Comments is not null, () =>
        {
            RuleFor(c => c.Comments.Aroma).NotEmpty().MinimumLength(Evaluation.MinCommentLength);
            RuleFor(c => c.Comments.Appearance).NotEmpty().MinimumLength(Evaluation.MinCommentLength);
            RuleFor(c => c.Comments.Flavor).NotEmpty().MinimumLength(Evaluation.MinCommentLength);
            RuleFor(c => c.Comments.Mouthfeel).NotEmpty().MinimumLength(Evaluation.MinCommentLength);
            RuleFor(c => c.Comments.Overall).NotEmpty().MinimumLength(Evaluation.MinCommentLength);
        });
    }
}
