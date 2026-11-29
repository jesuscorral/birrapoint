using BirraPoint.Common.Realtime;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Persistence;
using BirraPoint.Judging.TastingOrder.Shared;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Evaluations.CloseTable;

internal sealed class Handler(
    JudgingDbContext dbContext, IJudgeDirectory judgeDirectory, IEntryDirectory entryDirectory, IEventPublisher eventPublisher,
    JudgeTableAccess judgeTableAccess)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        var judges = await judgeDirectory.GetSignedInJudgesAsync(cancellationToken);
        var judgeId = await judgeTableAccess.FindActiveMembershipAsync(judges, request.TableId, cancellationToken);
        if (judgeId is null)
        {
            return null;
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // Row lock to serialize concurrent closers — two judges racing POST .../close at the same
        // instant must not both pass the not-already-closed check and both commit Closed (which
        // would also double-emit TableClosed to the organizer group). Same pattern as
        // TastingOrder/FixOrder/Handler.cs's one-shot table-state flip. The active TableJudge row
        // found above references an existing TastingTable (FK), so this is always found.
        var table = await dbContext.TastingTables
            .FromSqlInterpolated($"SELECT * FROM judging.\"TastingTables\" WHERE \"Id\" = {request.TableId} FOR UPDATE")
            .SingleAsync(cancellationToken);

        // Rejects an already-closed table right after the lock, before the reads below.
        table.EnsureNotClosed();

        var activeJudgeIds = await dbContext.TableJudges
            .Where(tj => tj.TastingTableId == request.TableId && tj.RemovedAt == null)
            .Select(tj => tj.JudgeId)
            .ToListAsync(cancellationToken);

        var sampleBeerEntryIds = await dbContext.TableSamples
            .Where(ts => ts.TastingTableId == request.TableId)
            .Select(ts => ts.BeerEntryId)
            .ToListAsync(cancellationToken);

        var blindCodeByEntryId = (await entryDirectory.GetSamplesAsync(sampleBeerEntryIds, cancellationToken))
            .ToDictionary(kv => kv.Key, kv => kv.Value.BlindCode);

        // Single fetch reused for both the completeness check and the consolidated-mean
        // computation below — the table's evaluations are read-only from this handler's point of
        // view (it only ever mutates the table's state), so one snapshot suffices.
        var evaluationRows = await dbContext.Evaluations
            .Where(e => e.TastingTableId == request.TableId)
            .Select(e => new { e.JudgeId, e.BeerEntryId, e.Total })
            .ToListAsync(cancellationToken);

        var openDiscrepancyEntryIds = await dbContext.DiscrepancyAlerts
            .Where(d => d.TastingTableId == request.TableId && d.Status == DiscrepancyStatus.Open)
            .Select(d => d.BeerEntryId)
            .Distinct()
            .ToListAsync(cancellationToken);

        // The aggregate decides: already closed, evaluations missing, discrepancy open — in that order (FR-032/FR-033).
        table.Close(
            new TableCloseFacts(
                activeJudgeIds,
                sampleBeerEntryIds,
                evaluationRows.Select(e => (e.JudgeId, e.BeerEntryId)).ToList(),
                openDiscrepancyEntryIds,
                blindCodeByEntryId),
            DateTimeOffset.UtcNow);

        var consolidatedScores = evaluationRows
            .GroupBy(e => e.BeerEntryId)
            .Select(g => new ConsolidatedScoreDto(
                blindCodeByEntryId[g.Key], Evaluation.ConsolidatedMean(g.Select(e => e.Total).ToList())))
            .ToList();

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // Emitted only after the transaction above commits (contracts/signalr-hub.md §Delivery
        // semantics). Two separate publishes with different payload shapes per audience
        // (contracts/signalr-hub.md's TableClosed rows): the judge group only learns the table is
        // closed; the organizer group also gets the consolidated means (FR-042).
        await eventPublisher.PublishToTableAsync(
            request.TableId, "TableClosed", new { tableId = request.TableId }, CancellationToken.None);

        await eventPublisher.PublishToOrganizersAsync(
            table.CompetitionId,
            "TableClosed",
            new { tableId = request.TableId, consolidatedScores },
            CancellationToken.None);

        return new Response(consolidatedScores);
    }
}
