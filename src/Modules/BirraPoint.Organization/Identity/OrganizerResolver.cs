using BirraPoint.Organization.Accounts.Shared;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Identity;

/// <summary>
/// Resolves the <see cref="Organizer"/> row for the current caller, creating it lazily on first
/// use: no Organizer row can exist before an organizer's first authenticated action, since
/// organizers self-register in Keycloak (registrationAllowed). Takes the caller's claims as primitives, so it stays a
/// plain data operation with no request-scoped dependency.
/// </summary>
internal interface IOrganizerResolver
{
    /// <summary>Fails with <see cref="OrganizationError.EmailNotVerified"/> when the row could only be recognised by an
    /// email the caller has not proven to own (FR-280).</summary>
    Task<Organizer> ResolveOrCreateAsync(
        string sub, string? email, bool emailVerified, string? givenName, string? familyName, CancellationToken ct = default);
}

internal sealed class OrganizerResolver(OrganizationDbContext db) : IOrganizerResolver
{
    public async Task<Organizer> ResolveOrCreateAsync(
        string sub, string? email, bool emailVerified, string? givenName, string? familyName, CancellationToken ct = default)
    {
        var organizer = await db.Organizers.FirstOrDefaultAsync(o => o.KeycloakUserId == sub, ct);
        if (organizer is not null)
        {
            return organizer;
        }

        // Under the lock, two first uses at once (a double click, two tabs) create one row, and an erasure at the same time
        // either sees the row and keeps the account, or is seen here (FR-352, FR-353).
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockJudgeProfileAsync(sub, ct);
        await db.EnsureNotErasedAsync(sub, ct);
        organizer = await db.Organizers.FirstOrDefaultAsync(o => o.KeycloakUserId == sub, ct)
            ?? await AdoptOrCreateAsync(sub, email, emailVerified, givenName, familyName, ct);
        await transaction.CommitAsync(ct);
        return organizer;
    }

    private async Task<Organizer> AdoptOrCreateAsync(
        string sub, string? email, bool emailVerified, string? givenName, string? familyName, CancellationToken ct)
    {

        // Keycloak's `sub` for a given person can change independently of the Organizer row here
        // (realm re-import, the dev container losing its store, an admin recreating the account) —
        // Email is the stable link across that. Without this fallback, a returning organizer whose
        // sub no longer matches hits the unique index on Email on the insert below and every write
        // (including creating another competition) fails with a DbUpdateException.
        if (!string.IsNullOrWhiteSpace(email))
        {
            var organizer = await db.Organizers.FirstOrDefaultAsync(o => o.Email == email, ct);
            if (organizer is not null)
            {
                // The row carries the connected Stripe account: only the proven owner of the address takes it over.
                if (!emailVerified)
                {
                    throw new OrganizationException(
                        OrganizationError.EmailNotVerified, "This email belongs to another organizer. Verify it to continue.");
                }

                organizer.KeycloakUserId = sub;
                await db.SaveChangesAsync(ct);
                return organizer;
            }
        }

        var created = new Organizer
        {
            KeycloakUserId = sub,
            // Keycloak always issues an `email` claim for real users (birrapoint-realm.json
            // requires it), but fall back to a sub-derived placeholder rather than throwing —
            // defensive against test/service tokens minted without one.
            Email = string.IsNullOrWhiteSpace(email) ? $"{sub}@unknown.birrapoint.local" : email,
            FirstName = string.IsNullOrWhiteSpace(givenName) ? "Organizer" : givenName,
            LastName = string.IsNullOrWhiteSpace(familyName) ? sub : familyName,
        };

        db.Organizers.Add(created);
        await db.SaveChangesAsync(ct);
        return created;
    }
}
