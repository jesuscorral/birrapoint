using BirraPoint.Organization.Domain;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Persistence;

/// <summary>
/// The competition row lock that puts in one order everything that races on the choice of judges and the Best of Show
/// flags and the entry limit: applications, decisions, state changes, judge registration, imports, brewer registrations and
/// category changes. Call it inside a transaction and
/// before the row is otherwise read, so the tracked instance is the locked one.
/// </summary>
internal static class CompetitionLocks
{
    public static Task<Competition?> LockCompetitionAsync(
        this OrganizationDbContext dbContext, Guid competitionId, CancellationToken cancellationToken) =>
        dbContext.Competitions
            .FromSqlInterpolated($"SELECT * FROM organization.\"Competitions\" WHERE \"Id\" = {competitionId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>Like <see cref="LockCompetitionAsync"/>, for the callers that know the public identifier.</summary>
    public static Task<Competition?> LockCompetitionBySlugAsync(
        this OrganizationDbContext dbContext, string slug, CancellationToken cancellationToken) =>
        dbContext.Competitions
            .FromSqlInterpolated($"SELECT * FROM organization.\"Competitions\" WHERE \"Slug\" = {slug} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>Like <see cref="LockCompetitionAsync"/>; null when the competition is not the organizer's.</summary>
    public static Task<Competition?> LockOwnedCompetitionAsync(
        this OrganizationDbContext dbContext, Guid competitionId, string ownerUserId, CancellationToken cancellationToken) =>
        dbContext.Competitions
            .FromSqlInterpolated(
                $"SELECT * FROM organization.\"Competitions\" WHERE \"Id\" = {competitionId} AND \"CreatedByUserId\" = {ownerUserId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
}
