using BirraPoint.Common.Modules;
using FluentValidation;
using MediatR;

namespace BirraPoint.Organization.Accounts.EraseData;

/// <summary>The account is always the caller's own (FR-348), so the request only carries the typed word.</summary>
internal sealed record Request(string? Confirmation) : ICommand<Unit>;

internal sealed class Validator : AbstractValidator<Request>
{
    private const string Word = "BORRAR";

    public Validator()
    {
        RuleFor(c => c.Confirmation)
            .Must(word => string.Equals(word, Word, StringComparison.Ordinal))
            .WithMessage($"The confirmation must be {Word}.");
    }
}
