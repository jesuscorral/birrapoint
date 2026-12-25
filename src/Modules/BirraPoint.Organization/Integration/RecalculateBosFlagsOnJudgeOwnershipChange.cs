using BirraPoint.Common.Persistence;
using BirraPoint.Contracts.Organization;
using BirraPoint.Contracts.Organization.IntegrationEvents;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Integration;

/// <summary>
/// Recomputes the Best of Show flags after a judge's ownership changed (FR-226, FR-248). Done here because a link can
/// happen inside a request that may not take the competition lock. All entries of the competition are recomputed: which
/// ones the judge owned before is no longer known. Reads current state, so repeats and any order give the same flags.
/// </summary>
internal sealed class RecalculateBosFlagsOnJudgeOwnershipChange(
    OrganizationDbContext dbContext, BosFlagRecalculator bosFlagRecalculator, SharedTransaction sharedTransaction)
    : IConsumer<JudgeOwnershipChanged>
{
    public async Task Consume(ConsumeContext<JudgeOwnershipChanged> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var competitionId = context.Message.CompetitionId;

        // The delivery's transaction holds the lock until the reaction commits.
        sharedTransaction.Enlist(dbContext);
        var competition = await dbContext.LockCompetitionAsync(competitionId, context.CancellationToken);
        if (competition is null || competition.State == CompetitionState.Finalized)
        {
            return;
        }

        var entryIds = await dbContext.BeerEntries
            .Where(e => e.CompetitionId == competitionId)
            .Select(e => e.Id)
            .ToListAsync(context.CancellationToken);
        await bosFlagRecalculator.RecalculateAsync(competitionId, entryIds, context.CancellationToken);
        await dbContext.SaveChangesAsync(context.CancellationToken);
    }
}
