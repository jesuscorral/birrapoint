using BirraPoint.Common.Modules;
using BirraPoint.Organization.Domain;
using FluentValidation;

namespace BirraPoint.Organization.JudgeApplications.Decide;

/// <summary>Returns false when the competition is not the caller's or has no such application — endpoint maps that to a
/// plain 404.</summary>
internal sealed record Request(Guid CompetitionId, Guid ApplicationId, string? Decision) : ICommand<bool>;

internal sealed class Validator : AbstractValidator<Request>
{
    private static readonly string[] Decisions = [nameof(JudgeApplicationStatus.Accepted), nameof(JudgeApplicationStatus.Rejected)];

    public Validator()
    {
        RuleFor(c => c.Decision)
            .Must(decision => Decisions.Contains(decision, StringComparer.Ordinal))
            .WithMessage($"Decision must be one of: {string.Join(", ", Decisions)}.");
    }
}
