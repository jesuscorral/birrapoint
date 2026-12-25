using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Identity;

/// <summary>
/// The caller's judge records, one per competition (FR-225). A judge who applied is found by account and nothing is
/// written. A judge the organizer added, who has no account yet, is found by verified email and linked on this first
/// visit. Takes the caller's claims as primitives so it stays a plain data operation with no request-scoped dependency.
/// </summary>
internal interface IJudgeResolver
{
    Task<IReadOnlyList<Judge>> ResolveAndBackfillAsync(
        string sub, string? email, bool emailVerified, string? name, CancellationToken ct = default);
}

internal sealed class JudgeResolver(OrganizationDbContext db) : IJudgeResolver
{
    public async Task<IReadOnlyList<Judge>> ResolveAndBackfillAsync(
        string sub, string? email, bool emailVerified, string? name, CancellationToken ct = default)
    {
        var matched = await db.Judges.Where(JudgeIdentity.Matches(sub, emailVerified ? email : null)).ToListAsync(ct);
        var judges = JudgeIdentity.Own(sub, matched);

        var changed = false;
        foreach (var judge in judges.Where(judge => judge.KeycloakUserId is null))
        {
            judge.KeycloakUserId = sub;
            if (name is not null)
            {
                judge.DisplayName = name;
            }
            changed = true;
        }

        // Unlike IAuditWriter (which deliberately defers to the caller's own SaveChangesAsync to
        // stay atomic with a business change), this backfill is its own independent unit of work —
        // IJudgeDirectory.GetSignedInJudgesAsync is a read, so callers have no
        // reason to expect they must SaveChanges afterward. Persist here, not in the caller.
        if (changed)
        {
            await db.SaveChangesAsync(ct);
        }

        return judges;
    }
}
