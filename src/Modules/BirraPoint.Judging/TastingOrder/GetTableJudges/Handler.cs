using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Persistence;
using BirraPoint.Judging.TastingOrder.Shared;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.TastingOrder.GetTableJudges;

internal sealed class Handler(JudgingDbContext dbContext, IJudgeDirectory judgeDirectory, JudgeTableAccess judgeTableAccess)
    : IRequestHandler<Request, IReadOnlyList<Response>?>
{
    public async Task<IReadOnlyList<Response>?> Handle(Request request, CancellationToken cancellationToken)
    {
        var judges = await judgeDirectory.GetSignedInJudgesAsync(cancellationToken);
        var callerJudgeId = await judgeTableAccess.FindActiveMembershipAsync(judges, request.TableId, cancellationToken);
        if (callerJudgeId is null)
        {
            return null;
        }

        // Informational only (no editing capability hangs off this) — every other actively
        // assigned judge at the table, excluding the caller themselves. The directory orders by the
        // database's own collation, which (unlike StringComparer.Ordinal) sorts accented Spanish
        // names such as Álvaro/Ñuño correctly.
        var otherJudgeIds = await dbContext.TableJudges
            .AsNoTracking()
            .Where(tj => tj.TastingTableId == request.TableId && tj.RemovedAt == null && tj.JudgeId != callerJudgeId)
            .Select(tj => tj.JudgeId)
            .ToListAsync(cancellationToken);

        var summaries = await judgeDirectory.GetSummariesAsync(otherJudgeIds, cancellationToken);
        return summaries.Select(j => new Response(j.DisplayName, j.BjcpRank)).ToList();
    }
}
