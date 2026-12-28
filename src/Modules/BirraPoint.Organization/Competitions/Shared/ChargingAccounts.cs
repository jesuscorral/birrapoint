using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Competitions.Shared;

internal static class ChargingAccounts
{
    /// <summary>The account that takes the payments of a competition, or null while it cannot charge. It is the last status
    /// Stripe notified: nothing is asked here. Older competitions know their organizer only by the account that created
    /// them.</summary>
    public static Task<string?> ChargingAccountAsync(
        this OrganizationDbContext dbContext, Guid? organizerId, string createdByUserId, CancellationToken cancellationToken) =>
        dbContext.Organizers
            .AsNoTracking()
            .Where(o => (o.Id == organizerId || (organizerId == null && o.KeycloakUserId == createdByUserId)) && o.StripeChargesEnabled)
            .Select(o => o.StripeAccountId)
            .FirstOrDefaultAsync(cancellationToken);

    public static async Task<bool> CanChargeAsync(
        this OrganizationDbContext dbContext, Competition competition, CancellationToken cancellationToken) =>
        await dbContext.ChargingAccountAsync(competition.OrganizerId, competition.CreatedByUserId, cancellationToken) is not null;
}
