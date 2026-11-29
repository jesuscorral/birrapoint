using BirraPoint.Common.Modules;
using BirraPoint.Contracts.Catalog;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Persistence;
using BirraPoint.Judging.TastingOrder.Shared;
using BirraPoint.Judging.TastingOrder.Shared.Dtos;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.TastingOrder.FixOrder;

/// <summary>POST /me/tables/{tableId}/order (contracts/rest-api.md §Judge workspace, US6-4).
/// Returns null when the caller is not an active member of this table — the endpoint maps that
/// to a plain 404.</summary>
internal sealed record Request(Guid TableId, IReadOnlyList<Guid> OrderedBeerEntryIds)
    : ICommand<IReadOnlyList<JudgeSampleDto>?>;

internal sealed class Validator : AbstractValidator<Request>
{
    public Validator(JudgingDbContext dbContext, IJudgeDirectory judgeDirectory, JudgeTableAccess judgeTableAccess)
    {
        RuleFor(c => c.OrderedBeerEntryIds).NotNull();

        RuleFor(c => c)
            .MustAsync(async (command, cancellationToken) =>
            {
                var judges = await judgeDirectory.GetSignedInJudgesAsync(cancellationToken);
                var judgeId = await judgeTableAccess.FindActiveMembershipAsync(judges, command.TableId, cancellationToken);
                if (judgeId is null)
                {
                    // Not a member — the handler 404s instead; failing validation here would leak
                    // this table's existence to a non-member (Tables/Shared/CommonTableValidationRules
                    // ownership-scoping convention).
                    return true;
                }

                var currentSampleIds = await dbContext.TableSamples
                    .Where(ts => ts.TastingTableId == command.TableId)
                    .Select(ts => ts.BeerEntryId)
                    .ToListAsync(cancellationToken);

                return TastingOrderRules.IsExactPermutation(command.OrderedBeerEntryIds, currentSampleIds);
            })
            .WithName(nameof(Request.OrderedBeerEntryIds))
            .WithMessage("orderedBeerEntryIds must be an exact permutation of the table's current samples, with no duplicates.")
            .When(c => c.OrderedBeerEntryIds is not null);
    }
}
