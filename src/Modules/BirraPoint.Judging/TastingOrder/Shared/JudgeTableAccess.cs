using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.TastingOrder.Shared;

/// <summary>
/// Shared judge-membership check for GetMyTables/GetTableSamples/FixOrder. Mirrors
/// CompetitionHub.JoinTable's KeycloakUserId/email matching (Realtime/CompetitionHub.cs), but is
/// built on <see cref="IJudgeDirectory.GetSignedInJudgesAsync"/> — which already resolves every
/// judge record matching the caller's email and backfills KeycloakUserId — rather than
/// re-deriving sub/email matching against raw claims here.
/// </summary>
internal sealed class JudgeTableAccess(JudgingDbContext dbContext)
{
    /// <summary>The caller's Judge id holding an active (non-removed) TableJudge row at this
    /// table, or null when none of the caller's resolved Judge rows are an active member —
    /// callers map that to a plain 404 (never reveal whether the table exists).</summary>
    public async Task<Guid?> FindActiveMembershipAsync(
        IReadOnlyList<JudgeSummary> callerJudges, Guid tableId, CancellationToken cancellationToken)
    {
        if (callerJudges.Count == 0)
        {
            return null;
        }

        var judgeIds = callerJudges.Select(j => j.Id).ToList();

        return await dbContext.TableJudges
            .AsNoTracking()
            .Where(tj => tj.TastingTableId == tableId && tj.RemovedAt == null && judgeIds.Contains(tj.JudgeId))
            .Select(tj => (Guid?)tj.JudgeId)
            .FirstOrDefaultAsync(cancellationToken);
    }
}
