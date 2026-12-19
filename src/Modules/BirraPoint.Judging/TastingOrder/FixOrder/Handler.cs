using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Persistence;
using BirraPoint.Judging.TastingOrder.Shared;
using BirraPoint.Judging.TastingOrder.Shared.Dtos;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.TastingOrder.FixOrder;

internal sealed class Handler(
    JudgingDbContext dbContext, IJudgeDirectory judgeDirectory, ICompetitionAccess competitionAccess,
    JudgeTableAccess judgeTableAccess, JudgeSampleProjector judgeSampleProjector)
    : IRequestHandler<Request, IReadOnlyList<JudgeSampleDto>?>
{
    public async Task<IReadOnlyList<JudgeSampleDto>?> Handle(Request request, CancellationToken cancellationToken)
    {
        var judges = await judgeDirectory.GetSignedInJudgesAsync(cancellationToken);
        var judgeId = await judgeTableAccess.FindActiveMembershipAsync(judges, request.TableId, cancellationToken);
        if (judgeId is null)
        {
            return null;
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // Row lock to serialize concurrent fixers — the one-shot guarantee (US6-4 / Clarification
        // Q1) must hold even when two judges race POST .../order at the same instant.
        var table = await dbContext.TastingTables
            .FromSqlInterpolated($"SELECT * FROM judging.\"TastingTables\" WHERE \"Id\" = {request.TableId} FOR UPDATE")
            .SingleAsync(cancellationToken);

        var competitionState = (await competitionAccess.GetAsync(table.CompetitionId, cancellationToken)
            ?? throw new InvalidOperationException("Competition of an existing table not found.")).State;

        var fixerName = table.OrderFixedByJudgeId is { } fixerId
            ? (await judgeDirectory.GetDisplayNamesAsync([fixerId], cancellationToken)).GetValueOrDefault(fixerId)
            : null;

        // The table's samples, as of the row lock, are part of the aggregate the order is fixed on: loading them tracked
        // attaches them to table.Samples. An organizer edit to the table's membership (still allowed while the competition
        // is Active) could otherwise race this call; the aggregate re-validates the permutation against what is loaded here.
        await dbContext.TableSamples
            .Where(ts => ts.TastingTableId == request.TableId)
            .LoadAsync(cancellationToken);

        table.FixOrder(judgeId.Value, request.OrderedBeerEntryIds, competitionState, fixerName, DateTimeOffset.UtcNow);

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // The push to the table's judges and the organizers comes from the table's domain-event handler, queued for after
        // this commit (FR-131).
        var result = await judgeSampleProjector.ProjectAsync(request.TableId, judgeId.Value, cancellationToken);
        return result;
    }
}
