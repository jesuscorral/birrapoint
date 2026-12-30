using BirraPoint.Common.Persistence;
using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Integration;

internal sealed class JudgeDirectory(
    OrganizationDbContext dbContext, ICurrentUser currentUser, SharedTransaction sharedTransaction) : IJudgeDirectory
{
    public async Task<IReadOnlyList<JudgeSummary>> GetSignedInJudgesAsync(CancellationToken cancellationToken = default)
    {
        return await dbContext.Judges
            .AsNoTracking()
            .Where(j => j.KeycloakUserId == currentUser.Sub)
            .Select(j => new JudgeSummary(j.Id, j.CompetitionId, j.Email, j.DisplayName, j.BjcpRank))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(
        IReadOnlyCollection<Guid> judgeIds, CancellationToken cancellationToken = default)
    {
        if (judgeIds.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var ids = judgeIds.Distinct().ToList();
        return await dbContext.Judges
            .AsNoTracking()
            .Where(j => ids.Contains(j.Id))
            .ToDictionaryAsync(j => j.Id, j => j.DisplayName, cancellationToken);
    }

    public async Task<IReadOnlyList<JudgeSummary>> GetSummariesAsync(
        IReadOnlyCollection<Guid> judgeIds, CancellationToken cancellationToken = default)
    {
        if (judgeIds.Count == 0)
        {
            return [];
        }

        var ids = judgeIds.Distinct().ToList();
        return await dbContext.Judges
            .AsNoTracking()
            .Where(j => ids.Contains(j.Id))
            .OrderBy(j => j.DisplayName)
            .Select(j => new JudgeSummary(
                j.Id, j.CompetitionId, ErasedIdentity.VisibleEmail(j.KeycloakUserId, j.Email), j.DisplayName, j.BjcpRank))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> FindJudgeIdsAsync(
        string keycloakUserId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(keycloakUserId);

        return await dbContext.Judges
            .AsNoTracking()
            .Where(j => j.KeycloakUserId == keycloakUserId)
            .Select(j => j.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlySet<Guid>> LockCompetitionJudgesAsync(
        Guid competitionId, IReadOnlyCollection<Guid> judgeIds, CancellationToken cancellationToken = default)
    {
        if (judgeIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        // The caller's transaction (on the scope's shared connection) holds the lock until it commits, so a judge
        // cannot be rejected between this read and the seat being saved.
        sharedTransaction.Enlist(dbContext);
        if (dbContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Judge rows can only be locked inside a transaction.");
        }

        var ids = judgeIds.Distinct().ToArray();
        return (await dbContext.Database
                .SqlQuery<Guid>(
                    $"SELECT \"Id\" AS \"Value\" FROM organization.\"Judges\" WHERE \"CompetitionId\" = {competitionId} AND \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR SHARE")
                .ToListAsync(cancellationToken))
            .ToHashSet();
    }

    public async Task<IReadOnlySet<Guid>> GetCompetitionJudgeIdsAsync(
        Guid competitionId, IReadOnlyCollection<Guid> judgeIds, CancellationToken cancellationToken = default)
    {
        if (judgeIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var ids = judgeIds.Distinct().ToList();
        return (await dbContext.Judges
                .AsNoTracking()
                .Where(j => j.CompetitionId == competitionId && ids.Contains(j.Id))
                .Select(j => j.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();
    }
}
