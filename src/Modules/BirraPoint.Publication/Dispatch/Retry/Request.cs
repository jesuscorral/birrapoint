using BirraPoint.Common.Modules;
using FluentValidation;

namespace BirraPoint.Publication.Dispatch.Retry;

/// <summary>Returns false when not found or not owned by the caller — endpoint maps that to a plain 404.</summary>
internal sealed record Request(Guid CompetitionId, IReadOnlyList<Guid> ParticipantIds) : ICommand<bool>;

internal sealed class Validator : AbstractValidator<Request>
{
    public Validator()
    {
        RuleFor(c => c.ParticipantIds).NotEmpty();
    }
}
