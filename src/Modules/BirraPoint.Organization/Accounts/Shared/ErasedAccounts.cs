using BirraPoint.Organization.Errors;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Accounts.Shared;

/// <summary>An access token outlives its account for some minutes: every operation that creates data for an account asks
/// here first (FR-353).</summary>
internal static class ErasedAccounts
{
    /// <summary>Whether the account was erased. One that stays, being an organizer's, does not count.</summary>
    public static Task<bool> IsErasedAsync(
        this OrganizationDbContext dbContext, string keycloakUserId, CancellationToken cancellationToken) =>
        dbContext.AccountErasures.AnyAsync(e => e.KeycloakUserId == keycloakUserId && !e.KeepsAccount, cancellationToken);

    public static async Task EnsureNotErasedAsync(
        this OrganizationDbContext dbContext, string keycloakUserId, CancellationToken cancellationToken)
    {
        if (await dbContext.IsErasedAsync(keycloakUserId, cancellationToken))
        {
            throw Refused();
        }
    }

    /// <summary>Like <see cref="EnsureNotErasedAsync"/>, and refuses too while the roles of an account that stays are still to
    /// be removed: a role granted now would be taken away.</summary>
    public static async Task EnsureTakesRolesAsync(
        this OrganizationDbContext dbContext, string keycloakUserId, CancellationToken cancellationToken)
    {
        if (await dbContext.AccountErasures.AnyAsync(
            e => e.KeycloakUserId == keycloakUserId && (!e.KeepsAccount || e.AccountClosedAt == null), cancellationToken))
        {
            throw Refused();
        }
    }

    private static OrganizationException Refused() =>
        new(OrganizationError.AccountErased, "The data of this account was erased.");
}
