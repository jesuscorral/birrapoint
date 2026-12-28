using BirraPoint.Organization.Domain;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Persistence;

/// <summary>The organizer row lock that puts in one order the creation of the connected account and the changes of its
/// status (FR-277, FR-282).</summary>
internal static class OrganizerLock
{
    /// <summary>Call it inside a transaction. The row is read again, because the instance may already be tracked with
    /// older values.</summary>
    public static async Task<Organizer> LockOrganizerAsync(
        this OrganizationDbContext dbContext, Guid organizerId, CancellationToken cancellationToken)
    {
        var organizer = await dbContext.Organizers
            .FromSqlInterpolated($"SELECT * FROM organization.\"Organizers\" WHERE \"Id\" = {organizerId} FOR UPDATE")
            .SingleAsync(cancellationToken);
        await dbContext.Entry(organizer).ReloadAsync(cancellationToken);
        return organizer;
    }
}
