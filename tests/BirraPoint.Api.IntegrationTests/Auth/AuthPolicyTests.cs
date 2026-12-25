using System.Net;
using System.Net.Http.Headers;
using BirraPoint.Api.IntegrationTests.TestHost;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.Auth;

/// <summary>
/// Proves the deny-by-default fallback policy (401), the ORGANIZER and BREWER role policies (403, FR-203), and
/// the owner-scoped 404 convention (no cross-owner existence leak, rest-api.md §Error catalog)
/// over real HTTP. No real ORGANIZER + owner-scoped REST endpoint exists on this branch yet, so
/// <see cref="TestOnlyAuthorizationEndpointsStartupFilter"/> supplies a diagnostic-only stand-in
/// that exercises the exact same policy/ownership pattern as
/// <c>CompetitionHub.JoinCompetitionAsOrganizer</c>.
/// </summary>
public sealed class AuthPolicyTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task RequestWithoutABearerTokenIsRejectedWith401()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync(Urls.Rel("/api/v1/styles"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task JudgeTokenOnOrganizerOnlyEndpointIsForbiddenWith403()
    {
        using var client = TestClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestJwtIssuer.IssueToken(sub: "kc-judge-1", roles: ["JUDGE"]));

        var response = await client.GetAsync(Urls.Rel("/__test/organizer-only"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task OrganizerTokenForACompetitionTheyDoNotOwnReturns404()
    {
        var competitionId = await SeedCompetitionOwnedByAsync("sub-owner-a");

        using var client = TestClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestJwtIssuer.IssueToken(sub: "sub-owner-b", roles: ["ORGANIZER"]));

        var response = await client.GetAsync(Urls.Rel($"/__test/organizer-only/competitions/{competitionId}"), TestContext.Current.CancellationToken);

        // Explicitly not 403: an organizer role holder must never learn (via a distinguishable
        // status code) that a competition they don't own exists.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task OrganizerTokenForTheirOwnCompetitionSucceeds()
    {
        const string ownerSub = "sub-owner-c";
        var competitionId = await SeedCompetitionOwnedByAsync(ownerSub);

        using var client = TestClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestJwtIssuer.IssueToken(sub: ownerSub, roles: ["ORGANIZER"]));

        var response = await client.GetAsync(Urls.Rel($"/__test/organizer-only/competitions/{competitionId}"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("BREWER", HttpStatusCode.OK)]
    [InlineData("ORGANIZER", HttpStatusCode.Forbidden)]
    [InlineData("JUDGE", HttpStatusCode.Forbidden)]
    [InlineData(null, HttpStatusCode.Forbidden)]
    public async Task BrewerOnlyEndpointAdmitsOnlyTheBrewerRole(string? role, HttpStatusCode expected)
    {
        using var client = TestClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", TestJwtIssuer.IssueToken(sub: "kc-policy-caller", roles: role is null ? [] : [role]));

        var response = await client.GetAsync(Urls.Rel("/__test/brewer-only"), TestContext.Current.CancellationToken);

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/v1/competitions")]
    [InlineData("POST", "/api/v1/competitions")]
    [InlineData("GET", "/api/v1/me/tables")]
    public async Task BrewerTokenOnOrganizerAndJudgeOperationsIsForbiddenWith403(string method, string path)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestJwtIssuer.IssueToken(sub: "kc-brewer-1", roles: ["BREWER"]));
        using var request = new HttpRequestMessage(new HttpMethod(method), Urls.Rel(path));

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private HttpClient TestClient() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IStartupFilter, TestOnlyAuthorizationEndpointsStartupFilter>()))
            .CreateClient();

    private async Task<Guid> SeedCompetitionOwnedByAsync(string ownerSub)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetTestDb();

        var competition = OrganizationSeed.Competition($"Auth policy test {Guid.NewGuid()}", "Test venue", DateOnly.FromDateTime(DateTime.UtcNow), DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1)), ownerSub);
        db.Competitions.Add(competition);
        await db.SaveChangesAsync();

        return competition.Id;
    }
}
