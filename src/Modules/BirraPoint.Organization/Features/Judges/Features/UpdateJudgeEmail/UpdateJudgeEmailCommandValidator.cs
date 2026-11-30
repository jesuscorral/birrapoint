using BirraPoint.Common.Persistence;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Features.Judges.Features.UpdateJudgeEmail;

internal sealed class UpdateJudgeEmailCommandValidator : AbstractValidator<UpdateJudgeEmailCommand>
{
    public UpdateJudgeEmailCommandValidator(OrganizationDbContext dbContext, ICurrentUser currentUser)
    {
        RuleFor(c => c.Email)
            .NotEmpty()
            .EmailAddress()
            .DependentRules(() =>
                RuleFor(c => c)
                    .MustAsync((command, cancellationToken) => IsUniqueWithinOwnedCompetitionAsync(dbContext, currentUser, command, cancellationToken))
                    .WithName(nameof(UpdateJudgeEmailCommand.Email))
                    .WithMessage("This email is already registered to another judge in this competition."));
    }

    private static async Task<bool> IsUniqueWithinOwnedCompetitionAsync(
        OrganizationDbContext dbContext, ICurrentUser currentUser, UpdateJudgeEmailCommand command, CancellationToken cancellationToken)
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
