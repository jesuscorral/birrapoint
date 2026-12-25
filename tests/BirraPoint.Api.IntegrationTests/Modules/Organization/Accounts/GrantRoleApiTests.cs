using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.TestHost;
using BuildingBlocks.Keycloak.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Accounts;

/// <summary><c>POST /api/v1/me/roles</c> (FR-196, FR-197, ADR-0049): the caller obtains one of three roles for
/// their own account.</summary>
public sealed class GrantRoleApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Path = "/api/v1/me/roles";

    private FakeKeycloakAdminClient Keycloak =>
        (FakeKeycloakAdminClient)factory.Services.GetRequiredService<IKeycloakAdminClient>();

    [Theory]
    [InlineData("ORGANIZER")]
    [InlineData("JUDGE")]
    [InlineData("BREWER")]
    public async Task CallerWithNoRoleObtainsTheRequestedRoleForTheirOwnAccount(string role)
    {
        var sub = NewSubject();
        using var client = ClientFor(sub);

        var response = await PostRoleAsync(client, role);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal([role], Keycloak.GrantedRoles(sub));
    }

    [Fact]
    public async Task RepeatingAGrantSucceeds()
    {
        var sub = NewSubject();
        using var client = ClientFor(sub, "JUDGE");

        var first = await PostRoleAsync(client, "JUDGE");
        var second = await PostRoleAsync(client, "JUDGE");

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        Assert.Equal(["JUDGE"], Keycloak.GrantedRoles(sub).Distinct());
    }

    [Theory]
    [InlineData("ADMIN")]
    [InlineData("organizer")]
    [InlineData("offline_access")]
    [InlineData("default-roles-birrapoint")]
    [InlineData("")]
    [InlineData(null)]
    public async Task AnyOtherValueIsRejectedAsInvalidAndGrantsNothing(string? role)
    {
        var sub = NewSubject();
        using var client = ClientFor(sub);

        var response = await PostRoleAsync(client, role);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("urn:birrapoint:validation", problem.GetProperty("type").GetString());
        Assert.Empty(Keycloak.GrantedRoles(sub));
    }

    [Fact]
    public async Task RequestWithoutABearerTokenIsRejectedWith401()
    {
        using var client = factory.CreateClient();

        var response = await PostRoleAsync(client, "ORGANIZER");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static string NewSubject() => $"kc-account-{Guid.NewGuid():N}";

    private static Task<HttpResponseMessage> PostRoleAsync(HttpClient client, string? role) =>
        client.PostAsJsonAsync(Urls.Rel(Path), new { role }, TestContext.Current.CancellationToken);

    private HttpClient ClientFor(string sub, params string[] roles)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestJwtIssuer.IssueToken(sub, roles: roles));
        return client;
    }
}
