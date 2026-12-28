using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BirraPoint.Organization.Identity;

/// <summary>
/// Resolves the <see cref="Organizer"/> row for the current caller, creating it lazily on first
/// use. Unlike <see cref="IJudgeResolver"/> — which only ever backfills a pre-existing invited
/// row — no Organizer row can exist before an organizer's first authenticated action, since
/// organizers self-register in Keycloak (registrationAllowed) rather than being provisioned ahead
/// of time. Takes the caller's claims as primitives, like <see cref="JudgeResolver"/>.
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

        // Keycloak's `sub` for a given person can change independently of the Organizer row here
        // (realm re-import, the dev container losing its store, an admin recreating the account) —
        // Email is the stable link across that. Without this fallback, a returning organizer whose
        // sub no longer matches hits the unique index on Email on the insert below and every write
        // (including creating another competition) fails with a DbUpdateException.
        if (!string.IsNullOrWhiteSpace(email))
        {
            organizer = await db.Organizers.FirstOrDefaultAsync(o => o.Email == email, ct);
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

        organizer = new Organizer
        {
            KeycloakUserId = sub,
            // Keycloak always issues an `email` claim for real users (birrapoint-realm.json
            // requires it), but fall back to a sub-derived placeholder rather than throwing —
            // defensive against test/service tokens minted without one.
            Email = string.IsNullOrWhiteSpace(email) ? $"{sub}@unknown.birrapoint.local" : email,
            FirstName = string.IsNullOrWhiteSpace(givenName) ? "Organizer" : givenName,
            LastName = string.IsNullOrWhiteSpace(familyName) ? sub : familyName,
        };

        db.Organizers.Add(organizer);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two first uses at once (a double click, two tabs): the other one created the row.
            db.Entry(organizer).State = EntityState.Detached;
            if (await db.Organizers.FirstOrDefaultAsync(o => o.KeycloakUserId == sub, ct) is not { } created)
            {
                throw;
            }

            return created;
        }

        return organizer;
    }
}
