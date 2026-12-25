using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Entries.Shared;

/// <summary>The beers of one account (FR-264): anything else is as if it did not exist.</summary>
internal static class OwnEntries
{
    public static IQueryable<BeerEntry> OwnedBy(this OrganizationDbContext dbContext, string keycloakUserId) =>
        dbContext.BeerEntries.Where(e =>
            dbContext.Participants.Any(p => p.Id == e.ParticipantId && p.KeycloakUserId == keycloakUserId));

    /// <summary>
    /// Takes the competition's row and then the beer's, in the caller's transaction, and only then loads the beer. Seating
    /// locks the beer's row too, so what the caller reads afterwards about tables stays true until it commits (FR-273).
    /// Null when the account has no such beer.
    /// </summary>
    public static async Task<(Competition Competition, BeerEntry Entry)?> LockOwnEntryAsync(
        this OrganizationDbContext dbContext, string keycloakUserId, Guid entryId, CancellationToken cancellationToken)
    {
        var competitionId = await dbContext.OwnedBy(keycloakUserId)
            .Where(e => e.Id == entryId)
            .Select(e => (Guid?)e.CompetitionId)
            .SingleOrDefaultAsync(cancellationToken);
        if (competitionId is null)
        {
            return null;
        }

        var competition = (await dbContext.LockCompetitionAsync(competitionId.Value, cancellationToken))!;
        var entry = await dbContext.BeerEntries
            .FromSqlInterpolated($"SELECT * FROM organization.\"BeerEntries\" WHERE \"Id\" = {entryId} FOR UPDATE")
            .SingleAsync(cancellationToken);
        await dbContext.Entry(entry).Collection(e => e.Collaborators).LoadAsync(cancellationToken);

        return (competition, entry);
    }
}
