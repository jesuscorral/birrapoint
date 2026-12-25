using BirraPoint.Common.Modules;
using BirraPoint.Common.Security;
using FluentValidation;
using MediatR;

namespace BirraPoint.Organization.Accounts.GrantRole;

/// <summary>The account is always the caller's own (FR-197), so the request names only the role.</summary>
internal sealed record Request(string? Role) : ICommand<Unit>;

internal sealed class Validator : AbstractValidator<Request>
{
    // FR-197: a closed list, compared by exact name. It is what keeps any other realm role out of reach.
    private static readonly string[] GrantableRoles = [Policies.Organizer, Policies.Judge, Policies.Brewer];

    public Validator()
    {
        RuleFor(c => c.Role)
            .Must(role => GrantableRoles.Contains(role, StringComparer.Ordinal))
            .WithMessage($"Role must be one of: {string.Join(", ", GrantableRoles)}.");
    }
}
