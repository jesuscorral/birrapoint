using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Evaluations.Shared;
using BirraPoint.Judging.Persistence;
using BirraPoint.Judging.TastingOrder.Shared;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Evaluations.CloseTable;

internal sealed class Handler(
    JudgingDbContext dbContext, IJudgeDirectory judgeDirectory, JudgeTableAccess judgeTableAccess, TableCloseFactsLoader factsLoader)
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

        // Computed once: the response and the organizers' push (from the table's domain event) carry the same means.
        var facts = await factsLoader.LoadAsync(request.TableId, cancellationToken);

        // The aggregate decides: already closed, evaluations missing, discrepancy open — in that order (FR-032/FR-033).
        table.Close(facts, DateTimeOffset.UtcNow);

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // The push to the table's judges and the organizers (with the consolidated means, FR-042) comes from the table's
        // domain-event handler, queued for after this commit (FR-131).
        return new Response(facts.ConsolidatedScores ?? []);
    }
}
