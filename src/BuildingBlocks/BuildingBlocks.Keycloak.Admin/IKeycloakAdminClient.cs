namespace BuildingBlocks.Keycloak.Admin;

/// <summary>Role grants via the Keycloak Admin REST API: kept to the call hosts need, not a general SDK.</summary>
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
}
