using BirraPoint.Common.Modules;
using BirraPoint.Organization.JudgeApplications.Shared;
using FluentValidation;

namespace BirraPoint.Organization.JudgeApplications.Submit;

/// <summary>Name and email are the account's (FR-215), so the request carries only the judge data. Returns null when no
/// published competition has the slug — endpoint maps that to a plain 404.</summary>
internal sealed record Request(
    string Slug, string? BjcpRank, string? BjcpId, string? PreferredCategory, string? Preferences,
    AllergiesBody? Allergies) : ICommand<Response?>;

internal sealed class Validator : AbstractValidator<Request>
{
    public Validator()
    {
        RuleFor(c => c.BjcpRank).MaximumLength(100);
        RuleFor(c => c.BjcpId).MaximumLength(50);
        RuleFor(c => c.PreferredCategory).MaximumLength(200);
        RuleFor(c => c.Preferences).MaximumLength(2000);
        RuleFor(c => c.Allergies!).SetValidator(new AllergiesBody.Validator()).When(c => c.Allergies is not null);
    }
}
