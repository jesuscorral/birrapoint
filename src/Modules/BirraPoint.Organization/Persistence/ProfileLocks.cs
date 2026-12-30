using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Persistence;

/// <summary>
/// The locks of what one account shares between competitions, which the competition lock does not order. Always taken after
/// that lock, inside a transaction, and the judge's before the brewer's. Whoever creates data for an account holds one of
/// them, so an erasure, which takes both, comes entirely before or after (FR-353).
/// </summary>
internal static class ProfileLocks
{
    public static Task LockJudgeProfileAsync(
        this OrganizationDbContext dbContext, string keycloakUserId, CancellationToken cancellationToken) =>
        LockAsync(dbContext, "organization.judge-profile:" + keycloakUserId, cancellationToken);

    public static Task LockBrewerProfileAsync(
        this OrganizationDbContext dbContext, string keycloakUserId, CancellationToken cancellationToken) =>
        LockAsync(dbContext, "organization.brewer-profile:" + keycloakUserId, cancellationToken);

    private static Task<int> LockAsync(OrganizationDbContext dbContext, string key, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({key}))", cancellationToken);
}
