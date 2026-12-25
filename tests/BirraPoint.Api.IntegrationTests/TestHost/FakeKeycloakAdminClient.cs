using System.Collections.Concurrent;
using BuildingBlocks.Keycloak.Admin;

namespace BirraPoint.Api.IntegrationTests.TestHost;

/// <summary>Test double — returns a temporary password (numbered per reset, so a test can tell which one was emailed) instantly instead of calling a real Keycloak Admin REST API.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes",
    Justification = "Instantiated by the DI container / host, not by direct construction.")]
internal sealed class FakeKeycloakAdminClient : IKeycloakAdminClient
{
    private readonly ConcurrentDictionary<string, int> _passwordResetCallCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _requestedRoles = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _activeAccounts = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, int> _ensureCallCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ConcurrentQueue<string>> _grantedRoles = new(StringComparer.Ordinal);

    /// <summary>Registered singleton — used by regression tests to assert a judge's password was (not) reset again.</summary>
    public int PasswordResetCallCount(string email) => _passwordResetCallCounts.GetValueOrDefault(email);

    /// <summary>Every <c>EnsureUserWithTemporaryPasswordAsync</c> call for <paramref name="email"/>, whether or not it reset
    /// a password: the number of times the host asked Keycloak to provision that judge (FR-140).</summary>
    public int EnsureCallCount(string email) => _ensureCallCounts.GetValueOrDefault(email);

    /// <summary>The realm role last requested for <paramref name="email"/>, or <see langword="null"/> if never provisioned.</summary>
    public string? RequestedRole(string email) => _requestedRoles.GetValueOrDefault(email);

    /// <summary>Every realm role the host asked Keycloak to grant to <paramref name="userId"/>, in order.</summary>
    public IReadOnlyList<string> GrantedRoles(string userId) =>
        _grantedRoles.TryGetValue(userId, out var roles) ? [.. roles] : [];

    public Task GrantRealmRoleAsync(string userId, string realmRole, CancellationToken cancellationToken)
    {
        _grantedRoles.GetOrAdd(userId, _ => new ConcurrentQueue<string>()).Enqueue(realmRole);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Test seam: marks <paramref name="email"/> as an already-active Keycloak account (its own
    /// first-login UPDATE_PASSWORD already completed), so a subsequent
    /// EnsureUserWithTemporaryPasswordAsync call skips the reset — mirrors the real
    /// KeycloakAdminClient's behavior for an account shared across competitions/roles.
    /// </summary>
    public void MarkAccountActive(string email) => _activeAccounts[email] = 0;

    public Task<string?> EnsureUserWithTemporaryPasswordAsync(string email, string realmRole, CancellationToken cancellationToken)
    {
        _requestedRoles[email] = realmRole;
        _ensureCallCounts.AddOrUpdate(email, 1, (_, count) => count + 1);
        if (_activeAccounts.ContainsKey(email))
        {
            return Task.FromResult<string?>(null);
        }

        var resets = _passwordResetCallCounts.AddOrUpdate(email, 1, (_, count) => count + 1);
        return Task.FromResult<string?>($"Fake-Temp-Password-{resets}!");
    }

    public Task UpdateUserEmailAsync(string oldEmail, string newEmail, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
