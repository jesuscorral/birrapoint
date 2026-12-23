using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace BirraPoint.Api.IntegrationTests.TestHost;

/// <summary>What a competition needs before it can move to <c>Active</c> over HTTP (FR-183): a registration window,
/// sent on creation, and a category with at least one style, added just before publishing when the test defined none.</summary>
internal static class PublishableCompetition
{
    public const string RegistrationStart = "2026-05-01";
    public const string RegistrationEnd = "2026-07-31";

    private static readonly string[] DefaultStyles = ["21A"];

    public static async Task<HttpResponseMessage> TransitionStateAsync(HttpClient organizer, Guid competitionId, string target)
    {
        if (target == "Active")
        {
            await EnsureStyleCategoryAsync(organizer, competitionId);
        }

        return await organizer.PostAsJsonAsync(
            $"/api/v1/competitions/{competitionId}/state", new { target }, TestContext.Current.CancellationToken);
    }

    private static async Task EnsureStyleCategoryAsync(HttpClient organizer, Guid competitionId)
    {
        var path = Urls.Rel($"/api/v1/competitions/{competitionId}/categories");
        using var existing = await organizer.GetAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, existing.StatusCode);
        var body = await existing.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        if (body.GetProperty("categories").GetArrayLength() > 0)
        {
            return;
        }

        using var added = await organizer.PutAsJsonAsync(
            path,
            new { categories = new[] { new { name = "Publishable", displayOrder = 0, styleCodes = DefaultStyles } } },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
    }
}
