namespace BuildingBlocks.Keycloak.Admin;

/// <summary>Role changes and account deletion via the Keycloak Admin REST API: kept to the call hosts need, not a general SDK.</summary>
public interface IKeycloakAdminClient
{
    /// <summary>
    /// Grants <paramref name="realmRole"/> to an existing user. Idempotent, and never removes a role. Fails if the
    /// user or the role does not exist.
    /// </summary>
    /// <param name="userId">The Keycloak user id (the <c>sub</c> of the user's tokens).</param>
    /// <param name="realmRole">The realm role to grant.</param>
    /// <param name="cancellationToken">Cancels the Keycloak calls.</param>
    Task GrantRealmRoleAsync(string userId, string realmRole, CancellationToken cancellationToken);

    /// <summary>Whether the user has the realm role now, whatever their token says. A user that no longer exists has none.</summary>
    Task<bool> HasRealmRoleAsync(string userId, string realmRole, CancellationToken cancellationToken);

    /// <summary>Removes the named realm roles from a user and keeps the others. Roles they do not have, and a user that no
    /// longer exists, are not an error.</summary>
    Task RemoveRealmRolesAsync(string userId, IReadOnlyCollection<string> realmRoles, CancellationToken cancellationToken);

    /// <summary>Deletes the account, with its sessions. A user that no longer exists is not an error.</summary>
    Task DeleteUserAsync(string userId, CancellationToken cancellationToken);
}
