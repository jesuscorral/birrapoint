using BirraPoint.Publication.Domain;
using BirraPoint.Publication.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Publication.Dispatch.Shared;

internal static class ResultsPipelineQueries
{
    /// <summary>Loads the competition's pipeline row under <c>FOR UPDATE</c> in the open unit of work, or null when there is
    /// none. Every step that changes the stages, and every refresh that checks them, goes through this lock, so a refresh
    /// either sees the archive complete or is recorded before it completes (FR-139). Work that can fail and must record
    /// the failure runs before the lock: the failure write is a separate transaction on the same row and would wait on it.</summary>
    public static Task<ResultsPipeline?> LockPipelineAsync(
        this PublicationDbContext dbContext, Guid competitionId, CancellationToken cancellationToken) =>
        dbContext.ResultsPipelines
            .FromSqlInterpolated($"SELECT * FROM publication.\"ResultsPipelines\" WHERE \"CompetitionId\" = {competitionId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
}
