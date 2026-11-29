using BirraPoint.Common.Modules;
using BirraPoint.Contracts.Judging.Dtos;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Errors;
using BirraPoint.Judging.Evaluations.Shared;
using BirraPoint.Judging.Evaluations.Shared.Dtos;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BirraPoint.Judging.Evaluations.Submit;

/// <summary>POST /me/tables/{tableId}/evaluations (contracts/rest-api.md §Judge workspace,
/// FR-022/FR-023/FR-025/FR-029). Returns null when the caller is not an active member of this table
/// — the endpoint maps that to a plain 404, same convention as the FixOrder and GetTableSamples slices.</summary>
internal sealed record Request(
    Guid TableId, Guid BeerEntryId, EvaluationScoresDto Scores, EvaluationCommentsDto Comments,
    EvaluationDescriptorsDto? Descriptors, string? Feedback)
    : ICommand<Response?>;

/// <summary>
/// Score caps and comment-length rules only (FR-023/FR-025) — table membership/state/sequence are
/// intentionally NOT validated here (same convention as the FixOrder validator: failing
/// validation for a non-member would leak this table's existence via a 400 instead of the
/// handler's 404; the real precondition gating happens in the handler and throws JudgingException).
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

        // Session 2026-09-21: Descriptors is optional (EvaluationDescriptorsDto's own doc comment) —
        // only validated, never required, when present.
        RuleFor(c => c.Descriptors!).SetValidator(new EvaluationDescriptorsDtoValidator()).When(c => c.Descriptors is not null);
        RuleFor(c => c.Feedback).MaximumLength(4000);
    }
}
