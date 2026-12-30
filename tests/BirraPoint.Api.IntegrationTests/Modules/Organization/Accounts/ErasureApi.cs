using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using BuildingBlocks.Keycloak.Admin;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Accounts;

/// <summary>The caller erases their own data (contracts/rest-api.md §Accounts, <c>/me/erasure</c>).</summary>
internal static class ErasureApi
{
    internal const string Path = "/api/v1/me/erasure";

    /// <summary>An account with every claim, so that whatever is copied from the token can be looked for.</summary>
    internal sealed record Person(string Sub, string Email, string Name)
    {
        public static Person New(string prefix = "persona") =>
            new($"{Guid.NewGuid()}", $"{prefix}-{Guid.NewGuid():N}@brew.example", $"Persona {Guid.NewGuid():N}");
    }

    internal static HttpClient ClientFor(WebApplicationFactory<Program> factory, Person person, params string[] roles)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwtIssuer.IssueToken(
            person.Sub, person.Email, emailVerified: true, person.Name, roles.Length == 0 ? ["JUDGE", "BREWER"] : roles));
        return client;
    }

    internal static FakeKeycloakAdminClient Keycloak(WebApplicationFactory<Program> factory) =>
        (FakeKeycloakAdminClient)factory.Services.GetRequiredService<IKeycloakAdminClient>();

    internal static Task<JsonElement> PreviewAsync(HttpClient client) => GetJsonAsync(client, Path);

    internal static Task<HttpResponseMessage> EraseAsync(HttpClient client, string? confirmation = "BORRAR") =>
        client.PostAsJsonAsync(Path, new { confirmation }, TestContext.Current.CancellationToken);

    internal static async Task EraseOkAsync(HttpClient client)
    {
        using var response = await EraseAsync(client);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    /// <summary>The erasure is refused because of that competition, the preview says so too, and nothing changed.</summary>
    internal static async Task AssertBlockedAsync(string connectionString, HttpClient client, Guid competitionId, string reason)
    {
        await EventualAssert.OutboxDrainedAsync(connectionString);
        var before = await WholeDatabase.SnapshotAsync(connectionString);

        using var response = await EraseAsync(client);

        var problem = await AssertProblemAsync(response, HttpStatusCode.Conflict, "erasure-blocked");
        var refused = Assert.Single(problem.GetProperty("competitions").EnumerateArray());
        var announced = Assert.Single((await PreviewAsync(client)).GetProperty("blockedBy").EnumerateArray());
        foreach (var competition in new[] { refused, announced })
        {
            Assert.Equal(competitionId, competition.GetProperty("id").GetGuid());
            Assert.Equal(reason, Text(competition, "reason"));
            Assert.NotEmpty(Text(competition, "name")!);
        }

        Assert.Equal(before, await WholeDatabase.SnapshotAsync(connectionString));
    }
}
