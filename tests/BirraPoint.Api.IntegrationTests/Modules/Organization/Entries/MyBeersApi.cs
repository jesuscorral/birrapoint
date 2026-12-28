using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Entries;

/// <summary>Requests and reads of the brewer's own beers (contracts/rest-api.md §Brewer registration, under
/// <c>/me/entries</c>). Raw JSON only, so the tests depend on the contract.</summary>
internal static class MyBeersApi
{
    internal const string MinePath = "/api/v1/me/entries";

    internal static readonly string[] EntryKeys =
    [
        "abvPercent", "beerName", "bottlingDate", "brewDate", "categoryName", "collaboratorEmails", "entryInstructions",
        "hops", "id", "lockedReason", "malts", "otherIngredients", "payment", "status", "styleCode", "styleName", "submittedAt",
        "version", "yeast",
    ];

    internal static async Task<List<JsonElement>> MineAsync(HttpClient brewer) =>
        [.. (await GetJsonAsync(brewer, MinePath)).EnumerateArray()];

    /// <summary>The beer of the caller's list with that id.</summary>
    internal static async Task<JsonElement> MineAsync(HttpClient brewer, Guid entryId) =>
        Assert.Single(
            (await MineAsync(brewer)).SelectMany(c => c.GetProperty("entries").EnumerateArray()),
            e => e.GetProperty("id").GetGuid() == entryId);

    internal static Task<HttpResponseMessage> GetAsync(HttpClient brewer, Guid entryId) =>
        brewer.GetAsync(Urls.Rel($"{MinePath}/{entryId}"), TestContext.Current.CancellationToken);

    internal static Task<HttpResponseMessage> PutAsync(HttpClient brewer, Guid entryId, Dictionary<string, object?> body) =>
        brewer.PutAsJsonAsync($"{MinePath}/{entryId}", body, TestContext.Current.CancellationToken);

    internal static Task<HttpResponseMessage> WithdrawAsync(HttpClient brewer, Guid entryId) =>
        brewer.PostAsync(Urls.Rel($"{MinePath}/{entryId}/withdraw"), null, TestContext.Current.CancellationToken);

    internal static async Task WithdrawOkAsync(HttpClient brewer, Guid entryId)
    {
        using var response = await WithdrawAsync(brewer, entryId);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    internal static async Task<Guid> RegisterOneAsync(HttpClient brewer, string slug, Dictionary<string, object?> beer)
    {
        using var response = await RegisterAsync(brewer, slug, [beer]);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await JsonAsync(response)).GetProperty("entries")[0].GetProperty("id").GetGuid();
    }

    /// <summary>A beer as in the registration, plus the version the change is based on.</summary>
    internal static Dictionary<string, object?> Change(Competition competition, int version, string name = "Lupulo Manso")
    {
        var body = Beer(competition, name);
        body["version"] = version;
        return body;
    }

    internal static async Task<int> VersionAsync(HttpClient brewer, Guid entryId) =>
        (await MineAsync(brewer, entryId)).GetProperty("version").GetInt32();

    internal static Task<HttpResponseMessage> SeatAsync(HttpClient organizer, Guid competitionId, params Guid[] entryIds) =>
        organizer.PostAsJsonAsync(
            $"/api/v1/competitions/{competitionId}/tables",
            new { name = $"Mesa {Guid.NewGuid():N}", judgeIds = Array.Empty<Guid>(), beerEntryIds = entryIds },
            TestContext.Current.CancellationToken);

    internal static async Task<Guid> SeatOkAsync(HttpClient organizer, Guid competitionId, params Guid[] entryIds)
    {
        using var response = await SeatAsync(organizer, competitionId, entryIds);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await JsonAsync(response)).GetProperty("id").GetGuid();
    }

    internal static async Task<(string Status, string BeerName, bool Seated)> StoredAsync(ApiFactory factory, Guid entryId)
    {
        var token = TestContext.Current.CancellationToken;
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        var entry = await db.BeerEntries.AsNoTracking().SingleAsync(e => e.Id == entryId, token);
        var seated = await db.TableSamples.AsNoTracking().AnyAsync(s => s.BeerEntryId == entryId, token);
        return (entry.Status.ToString(), entry.BeerName!, seated);
    }

    internal static async Task<string> AssertLockedAsync(HttpResponseMessage response)
    {
        var problem = await AssertProblemAsync(response, HttpStatusCode.Conflict, "entry-locked");
        return problem.GetProperty("reason").GetString()!;
    }
}
