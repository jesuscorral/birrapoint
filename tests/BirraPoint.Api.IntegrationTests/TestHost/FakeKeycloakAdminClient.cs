using System.Collections.Concurrent;
using BuildingBlocks.Keycloak.Admin;

namespace BirraPoint.Api.IntegrationTests.TestHost;

/// <summary>Test double: records the changes instead of calling a real Keycloak Admin REST API.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes",
    Justification = "Instantiated by the DI container / host, not by direct construction.")]
internal sealed class FakeKeycloakAdminClient : IKeycloakAdminClient
{
    private readonly ConcurrentDictionary<string, ConcurrentQueue<string>> _grantedRoles = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, IReadOnlyCollection<string>> _removedRoles = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, byte> _deleted = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, int> _failures = new(StringComparer.Ordinal);

    /// <summary>Every realm role the host asked Keycloak to grant to <paramref name="userId"/>, in order.</summary>
    public IReadOnlyList<string> GrantedRoles(string userId) =>
        _grantedRoles.TryGetValue(userId, out var roles) ? [.. roles] : [];

    public IReadOnlyCollection<string> RemovedRoles(string userId) => _removedRoles.GetValueOrDefault(userId, []);

    public bool IsDeleted(string userId) => _deleted.ContainsKey(userId);

    /// <summary>Every later change of this user fails, as when Keycloak is down.</summary>
    public void FailFor(string userId) => _failures[userId] = 0;

    public void Recover(string userId) => _failures.TryRemove(userId, out _);

    /// <summary>The changes refused since <see cref="FailFor"/>.</summary>
    public int Refused(string userId) => _failures.GetValueOrDefault(userId);

    public Task GrantRealmRoleAsync(string userId, string realmRole, CancellationToken cancellationToken)
    {
        _grantedRoles.GetOrAdd(userId, _ => new ConcurrentQueue<string>()).Enqueue(realmRole);
        return Task.CompletedTask;
    }

    public Task<bool> HasRealmRoleAsync(string userId, string realmRole, CancellationToken cancellationToken)
    {
        Check(userId);
        return Task.FromResult(GrantedRoles(userId).Contains(realmRole, StringComparer.Ordinal));
    }

    public Task RemoveRealmRolesAsync(string userId, IReadOnlyCollection<string> realmRoles, CancellationToken cancellationToken)
    {
        Check(userId);
        _removedRoles[userId] = realmRoles;
        return Task.CompletedTask;
    }

    public Task DeleteUserAsync(string userId, CancellationToken cancellationToken)
    {
        Check(userId);
        _deleted[userId] = 0;
        return Task.CompletedTask;
    }

    private void Check(string userId)
    {
        if (_failures.ContainsKey(userId))
        {
            _failures.AddOrUpdate(userId, 1, (_, count) => count + 1);
            throw new HttpRequestException("Keycloak is down.");
        }
    }
}
