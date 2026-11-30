using BirraPoint.Common.Modules;
using FluentValidation;

namespace BirraPoint.Organization.Judges.Register;

/// <summary>Returns null when not found or not owned by the caller — endpoint maps that to a plain 404.</summary>
internal sealed record Request(Guid CompetitionId, IReadOnlyList<string> Emails) : ICommand<Response?>;

internal sealed class Validator : AbstractValidator<Request>
{
    public Validator()
    {
        RuleFor(c => c.Emails).NotEmpty();
        RuleForEach(c => c.Emails).NotEmpty().EmailAddress();
    }
}
