using BirraPoint.Organization.Domain;
using BuildingBlocks.Identity;

namespace BirraPoint.Organization.PaymentAccounts.Shared;

internal static class OwnOrganizer
{
    /// <summary>The caller's row, recognised by the account itself or by a verified email (FR-280), without creating or
    /// linking it. The account's own row comes first.</summary>
    public static IQueryable<Organizer> OwnedBy(this IQueryable<Organizer> organizers, ICurrentUser currentUser)
    {
        var sub = currentUser.Sub;
        var email = currentUser.EmailVerified ? currentUser.Email : null;
        return organizers
            .Where(o => o.KeycloakUserId == sub || (email != null && o.Email == email))
            .OrderByDescending(o => o.KeycloakUserId == sub);
    }
}
