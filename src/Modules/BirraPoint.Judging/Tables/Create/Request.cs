using BirraPoint.Common.Modules;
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

namespace BirraPoint.Judging.Tables.Create;

internal sealed record Request(Guid CompetitionId, string Name, IReadOnlyList<Guid> JudgeIds, IReadOnlyList<Guid> BeerEntryIds)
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
                CommonTableValidationRules.IsNameUniqueAsync(dbContext, owned, command.CompetitionId, excludeTableId: null, command.Name, cancellationToken))
            .WithName(nameof(Request.Name))
            .WithMessage("A table with this name already exists in this competition.")
            .When(c => !string.IsNullOrWhiteSpace(c.Name));

        RuleFor(c => c)
            .MustAsync((command, cancellationToken) =>
                CommonTableValidationRules.AllJudgesBelongToCompetitionAsync(judgeDirectory, owned, command.CompetitionId, command.JudgeIds, cancellationToken))
            .WithName(nameof(Request.JudgeIds))
            .WithMessage("One or more judges do not belong to this competition.");

        RuleFor(c => c)
            .MustAsync((command, cancellationToken) =>
                CommonTableValidationRules.AllEntriesAreAssignableAsync(dbContext, entryDirectory, owned, command.CompetitionId, excludeTableId: null, command.BeerEntryIds, cancellationToken))
            .WithName(nameof(Request.BeerEntryIds))
            .WithMessage("One or more beer entries do not belong to this competition or are already assigned to another table.");
    }
}
