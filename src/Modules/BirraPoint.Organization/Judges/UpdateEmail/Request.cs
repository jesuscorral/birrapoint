using BirraPoint.Common.Modules;
using BirraPoint.Common.Persistence;
using BirraPoint.Organization.Judges.Shared.Dtos;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Judges.UpdateEmail;

/// <summary>Returns null when not found or not owned by the caller — endpoint maps that to a plain 404.</summary>
internal sealed record Request(Guid CompetitionId, Guid JudgeId, string Email) : ICommand<JudgeProfileDto?>;

internal sealed class Validator : AbstractValidator<Request>
{
    public Validator(OrganizationDbContext dbContext, ICurrentUser currentUser)
    {
        RuleFor(c => c.Email)
            .NotEmpty()
            .EmailAddress()
            .DependentRules(() =>
                RuleFor(c => c)
                    .MustAsync((command, cancellationToken) => IsUniqueWithinOwnedCompetitionAsync(dbContext, currentUser, command, cancellationToken))
                    .WithName(nameof(Request.Email))
                    .WithMessage("This email is already registered to another judge in this competition."));
    }

    private static async Task<bool> IsUniqueWithinOwnedCompetitionAsync(
        OrganizationDbContext dbContext, ICurrentUser currentUser, Request command, CancellationToken cancellationToken)
    {
        var isOwnCompetition = await dbContext.Competitions.AnyAsync(
            c => c.Id == command.CompetitionId && c.CreatedByUserId == currentUser.Sub, cancellationToken);

        if (!isOwnCompetition)
        {
            return true;
        }

        // Case-insensitive, evaluated in PostgreSQL (see LikePattern).
        var emailPattern = LikePattern.Escape(command.Email);
        return await dbContext.Judges.AllAsync(
            j => j.Id == command.JudgeId
                || j.CompetitionId != command.CompetitionId
                || !EF.Functions.ILike(j.Email, emailPattern, LikePattern.EscapeCharacter),
            cancellationToken);
    }
}
