using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.TestHost;
using BuildingBlocks.Keycloak.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Accounts;

/// <summary>The per-account limit on <c>POST /api/v1/me/roles</c> (FR-197). Each test uses fresh subjects, so the shared
/// host's limiter state never leaks between tests.</summary>
public sealed class GrantRoleRateLimitTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const int PermitLimit = 10; // FR-197 default

    private FakeKeycloakAdminClient Keycloak =>
        (FakeKeycloakAdminClient)factory.Services.GetRequiredService<IKeycloakAdminClient>();

    [Fact]
    public async Task AnAccountOverTheLimitGets429WithRetryAfterAndNoGrant()
    {
        var sub = NewSubject();
        using var client = ClientFor(sub);
        await ExhaustAsync(client);

        using var rejected = await PostRoleAsync(client, "BREWER");

        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.True(rejected.Headers.RetryAfter?.Delta > TimeSpan.Zero, "A Retry-After in seconds is required.");
        var problem = await rejected.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("urn:birrapoint:rate-limited", problem.GetProperty("type").GetString());
        Assert.DoesNotContain("BREWER", Keycloak.GrantedRoles(sub));
    }

    [Fact]
    public async Task AnAccountOverTheLimitDoesNotThrottleAnother()
    {
        using var first = ClientFor(NewSubject());
        await ExhaustAsync(first);
        using (var rejected = await PostRoleAsync(first, "JUDGE"))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        }

        using var second = ClientFor(NewSubject());
        using var response = await PostRoleAsync(second, "JUDGE");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static string NewSubject() => $"kc-account-{Guid.NewGuid():N}";

    private static Task<HttpResponseMessage> PostRoleAsync(HttpClient client, string role) =>
        client.PostAsJsonAsync(Urls.Rel("/api/v1/me/roles"), new { role }, TestContext.Current.CancellationToken);

    private static async Task ExhaustAsync(HttpClient client)
    {
        for (var i = 0; i < PermitLimit; i++)
        {
            using var response = await PostRoleAsync(client, "JUDGE");
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }
    }

    private HttpClient ClientFor(string sub)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestJwtIssuer.IssueToken(sub));
        return client;
    }
}
