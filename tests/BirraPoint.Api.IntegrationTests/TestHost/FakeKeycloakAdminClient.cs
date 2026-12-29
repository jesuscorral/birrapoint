using System.Collections.Concurrent;
using BuildingBlocks.Keycloak.Admin;

namespace BirraPoint.Api.IntegrationTests.TestHost;

/// <summary>Test double: records the role grants instead of calling a real Keycloak Admin REST API.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes",
    Justification = "Instantiated by the DI container / host, not by direct construction.")]
internal sealed class FakeKeycloakAdminClient : IKeycloakAdminClient
{
    private readonly ConcurrentDictionary<string, ConcurrentQueue<string>> _grantedRoles = new(StringComparer.Ordinal);

    /// <summary>Every realm role the host asked Keycloak to grant to <paramref name="userId"/>, in order.</summary>
    public IReadOnlyList<string> GrantedRoles(string userId) =>
        _grantedRoles.TryGetValue(userId, out var roles) ? [.. roles] : [];

    public Task GrantRealmRoleAsync(string userId, string realmRole, CancellationToken cancellationToken)
    {
        _grantedRoles.GetOrAdd(userId, _ => new ConcurrentQueue<string>()).Enqueue(realmRole);
        return Task.CompletedTask;
    }
}
