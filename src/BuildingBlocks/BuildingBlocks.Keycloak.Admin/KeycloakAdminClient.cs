using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace BuildingBlocks.Keycloak.Admin;

internal sealed class KeycloakAdminClient : IKeycloakAdminClient
{
    private readonly HttpClient _httpClient;
    private readonly string _authority;
    private readonly string _clientId;
    private readonly string _clientSecret;

    public KeycloakAdminClient(HttpClient httpClient, IOptions<KeycloakAdminOptions> options)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(options);

        _httpClient = httpClient;
        var value = options.Value;
        _authority = value.Authority ?? throw new InvalidOperationException("Keycloak Authority is not configured.");
        _clientId = value.AdminClientId ?? throw new InvalidOperationException("Keycloak AdminClientId is not configured.");
        _clientSecret = value.AdminClientSecret ?? throw new InvalidOperationException("Keycloak AdminClientSecret is not configured.");
    }

    // ".../realms/birrapoint" -> ".../admin/realms/birrapoint" — no separate config key needed.
    private string AdminRealmBaseUrl => _authority.Replace("/realms/", "/admin/realms/", StringComparison.Ordinal);

    public async Task GrantRealmRoleAsync(string userId, string realmRole, CancellationToken cancellationToken)
    {
        var token = await GetAdminAccessTokenAsync(cancellationToken).ConfigureAwait(false);
        await EnsureRealmRoleAsync(userId, realmRole, token, cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveRealmRolesAsync(
        string userId, IReadOnlyCollection<string> realmRoles, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(realmRoles);
        var token = await GetAdminAccessTokenAsync(cancellationToken).ConfigureAwait(false);
        var roleMappings = $"{UserUrl(userId)}/role-mappings/realm";

        using var assignedRequest = Authorized(HttpMethod.Get, roleMappings, token);
        using var assignedResponse = await _httpClient.SendAsync(assignedRequest, cancellationToken).ConfigureAwait(false);
        if (assignedResponse.StatusCode == HttpStatusCode.NotFound)
        {
            return;
        }

        assignedResponse.EnsureSuccessStatusCode();
        var assigned = await assignedResponse.Content.ReadFromJsonAsync<JsonArray>(cancellationToken).ConfigureAwait(false);
        var toRemove = (assigned ?? [])
            .OfType<JsonObject>()
            .Where(role => realmRoles.Contains(role["name"]?.GetValue<string>() ?? string.Empty, StringComparer.Ordinal))
            .Select(role => role.DeepClone())
            .ToArray();
        if (toRemove.Length == 0)
        {
            return;
        }

        using var removeRequest = Authorized(HttpMethod.Delete, roleMappings, token);
        removeRequest.Content = JsonContent.Create(new JsonArray(toRemove));
        using var removeResponse = await _httpClient.SendAsync(removeRequest, cancellationToken).ConfigureAwait(false);
        EnsureDoneOrGone(removeResponse);
    }

    public async Task<bool> HasRealmRoleAsync(string userId, string realmRole, CancellationToken cancellationToken)
    {
        var token = await GetAdminAccessTokenAsync(cancellationToken).ConfigureAwait(false);
        using var request = Authorized(HttpMethod.Get, $"{UserUrl(userId)}/role-mappings/realm", token);
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        return response.StatusCode != HttpStatusCode.NotFound
            && await ContainsRoleAsync(response, realmRole, cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteUserAsync(string userId, CancellationToken cancellationToken)
    {
        var token = await GetAdminAccessTokenAsync(cancellationToken).ConfigureAwait(false);
        using var request = Authorized(HttpMethod.Delete, UserUrl(userId), token);
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        EnsureDoneOrGone(response);
    }

    private string UserUrl(string userId)
    {
        // An empty id would address the whole collection of users.
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        return $"{AdminRealmBaseUrl}/users/{Uri.EscapeDataString(userId)}";
    }

    private static HttpRequestMessage Authorized(HttpMethod method, string url, string token)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private static void EnsureDoneOrGone(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            response.EnsureSuccessStatusCode();
        }
    }

    private async Task<string> GetAdminAccessTokenAsync(CancellationToken cancellationToken)
    {
        var form = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = _clientId,
            ["client_secret"] = _clientSecret,
        };

        using var content = new FormUrlEncodedContent(form);
        using var response = await _httpClient.PostAsync(
            new Uri($"{_authority}/protocol/openid-connect/token", UriKind.Absolute), content, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var payload = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken).ConfigureAwait(false);
        return payload?["access_token"]?.GetValue<string>()
            ?? throw new InvalidOperationException("Keycloak token response did not include an access_token.");
    }

    // The realm's default-roles composite (assigned automatically on user creation) is not expected
    // to grant the role, so every account needs this explicit grant. Looked
    // up via the user-scoped "available roles" endpoint rather than the realm-scoped /roles/{name}:
    // the latter requires the realm-management view-realm permission, which a least-privilege
    // service account (manage-users/view-users only) does not have.
    private async Task EnsureRealmRoleAsync(string userId, string realmRole, string token, CancellationToken cancellationToken)
    {
        using var availableRolesRequest = new HttpRequestMessage(
            HttpMethod.Get, $"{AdminRealmBaseUrl}/users/{Uri.EscapeDataString(userId)}/role-mappings/realm/available");
        availableRolesRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var availableRolesResponse = await _httpClient.SendAsync(availableRolesRequest, cancellationToken).ConfigureAwait(false);
        availableRolesResponse.EnsureSuccessStatusCode();

        var availableRoles = await availableRolesResponse.Content.ReadFromJsonAsync<JsonArray>(cancellationToken).ConfigureAwait(false);
        var role = availableRoles?.OfType<JsonObject>().FirstOrDefault(candidate => string.Equals(candidate["name"]?.GetValue<string>(), realmRole, StringComparison.Ordinal));
        if (role is null)
        {
            // Absent from "available" is ambiguous by itself: it means either the role is already
            // assigned to this user (the common, correct-and-idempotent case), or the role does not
            // exist in this realm at all (wrong realm, partial import, renamed role — the same
            // silent-failure shape this method exists to fix). Disambiguate against the user's
            // actually-assigned roles instead of guessing.
            if (await UserHasRealmRoleAssignedAsync(userId, realmRole, token, cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            throw new InvalidOperationException(
                $"Keycloak realm role \"{realmRole}\" was not found among user {userId}'s available or " +
                "assigned realm roles — it may not exist in this realm.");
        }

        using var assignRoleRequest = new HttpRequestMessage(
            HttpMethod.Post, $"{AdminRealmBaseUrl}/users/{Uri.EscapeDataString(userId)}/role-mappings/realm")
        {
            Content = JsonContent.Create(new JsonArray(role.DeepClone())),
        };
        assignRoleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var assignRoleResponse = await _httpClient.SendAsync(assignRoleRequest, cancellationToken).ConfigureAwait(false);
        assignRoleResponse.EnsureSuccessStatusCode();
    }

    private async Task<bool> UserHasRealmRoleAssignedAsync(string userId, string realmRole, string token, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get, $"{AdminRealmBaseUrl}/users/{Uri.EscapeDataString(userId)}/role-mappings/realm");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        return await ContainsRoleAsync(response, realmRole, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> ContainsRoleAsync(HttpResponseMessage response, string realmRole, CancellationToken cancellationToken)
    {
        response.EnsureSuccessStatusCode();

        var assignedRoles = await response.Content.ReadFromJsonAsync<JsonArray>(cancellationToken).ConfigureAwait(false);
        return assignedRoles?.OfType<JsonObject>().Any(assigned => string.Equals(assigned["name"]?.GetValue<string>(), realmRole, StringComparison.Ordinal)) ?? false;
    }
}
