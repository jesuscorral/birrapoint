using BirraPoint.Common.Modules;
using BirraPoint.Contracts.Catalog;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Errors;
using BirraPoint.Judging.Persistence;
using BirraPoint.Judging.Tables.Shared;
using BirraPoint.Judging.Tables.Shared.Dtos;
using BuildingBlocks.Identity;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Tables.Update;

/// <summary>Returns null when not found or not owned by the caller — endpoint maps that to a plain 404.</summary>
internal sealed record Request(
    Guid CompetitionId, Guid TableId, string Name, IReadOnlyList<Guid> JudgeIds, IReadOnlyList<Guid> BeerEntryIds)
    : ICommand<TableMutationResult?>;

internal sealed class Validator : AbstractValidator<Request>
{
    public Validator(JudgingDbContext dbContext, ICompetitionAccess competitionAccess, ICurrentUser currentUser, IJudgeDirectory judgeDirectory, IEntryDirectory entryDirectory)
    {
        var owned = new OwnedCompetitionLookup(competitionAccess, currentUser);

        RuleFor(c => c.Name).NotEmpty().MaximumLength(100);

        RuleFor(c => c.JudgeIds)
            .Must(CommonTableValidationRules.HaveNoDuplicates)
            .WithMessage("Judge ids must not contain duplicates.");

        RuleFor(c => c.BeerEntryIds)
            .Must(CommonTableValidationRules.HaveNoDuplicates)
            .WithMessage("Beer entry ids must not contain duplicates.");

        RuleFor(c => c)
            .MustAsync((command, cancellationToken) =>
                CommonTableValidationRules.IsNameUniqueAsync(dbContext, owned, command.CompetitionId, command.TableId, command.Name, cancellationToken))
            .WithName(nameof(Request.Name))
            .WithMessage("A table with this name already exists in this competition.")
            .WhenAsync(async (command, ct) =>
                !string.IsNullOrWhiteSpace(command.Name) && await ShouldValidateAssignmentAsync(dbContext, owned, command.CompetitionId, command.TableId, ct));

        RuleFor(c => c)
            .MustAsync((command, cancellationToken) =>
                CommonTableValidationRules.AllJudgesBelongToCompetitionAsync(judgeDirectory, owned, command.CompetitionId, command.JudgeIds, cancellationToken))
            .WithName(nameof(Request.JudgeIds))
            .WithMessage("One or more judges do not belong to this competition.")
            .WhenAsync((command, ct) => ShouldValidateAssignmentAsync(dbContext, owned, command.CompetitionId, command.TableId, ct));

        RuleFor(c => c)
            .MustAsync((command, cancellationToken) =>
                CommonTableValidationRules.AllEntriesAreAssignableAsync(dbContext, entryDirectory, owned, command.CompetitionId, command.TableId, command.BeerEntryIds, cancellationToken))
            .WithName(nameof(Request.BeerEntryIds))
            .WithMessage("One or more beer entries do not belong to this competition or are already assigned to another table.")
            .WhenAsync((command, ct) => ShouldValidateAssignmentAsync(dbContext, owned, command.CompetitionId, command.TableId, ct));
    }

    internal static async Task<bool> ShouldValidateAssignmentAsync(
        JudgingDbContext dbContext, OwnedCompetitionLookup owned,
        Guid competitionId, Guid tableId, CancellationToken cancellationToken)
    {
        var competition = await owned.GetOwnedAsync(competitionId, cancellationToken);
        if (competition is null || competition.State == CompetitionState.InEvaluation)
        {
            return false;
        }

        return await dbContext.TastingTables.AnyAsync(
            t => t.Id == tableId && t.CompetitionId == competitionId, cancellationToken);
    }
}
