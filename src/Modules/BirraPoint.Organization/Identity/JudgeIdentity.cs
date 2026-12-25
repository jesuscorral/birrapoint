using System.Linq.Expressions;
using BirraPoint.Organization.Domain;

namespace BirraPoint.Organization.Identity;

/// <summary>Which judge records are the caller's (FR-225), shared by the REST resolution and the realtime group
/// authorization.</summary>
internal static class JudgeIdentity
{
    /// <summary>The records of the account, plus those the organizer added that have no account yet and carry the
    /// caller's verified email. A null <paramref name="verifiedEmail"/> never matches by email.</summary>
    public static Expression<Func<Judge, bool>> Matches(string sub, string? verifiedEmail)
    {
        ArgumentException.ThrowIfNullOrEmpty(sub);
        return judge => judge.KeycloakUserId == sub
            || (judge.KeycloakUserId == null && verifiedEmail != null && judge.Email == verifiedEmail);
    }

    /// <summary>Drops, from the matched records, those without an account in a competition where the account already
    /// has a record: one person is one judge per competition.</summary>
    public static IReadOnlyList<Judge> Own(string sub, IReadOnlyList<Judge> matched)
    {
        ArgumentNullException.ThrowIfNull(matched);
        var linked = matched.Where(j => string.Equals(j.KeycloakUserId, sub, StringComparison.Ordinal)).Select(j => j.CompetitionId).ToHashSet();
        return [.. matched.Where(j => string.Equals(j.KeycloakUserId, sub, StringComparison.Ordinal) || !linked.Contains(j.CompetitionId))];
    }
}
