using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Organization.Domain;
using BuildingBlocks.EmailSender;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Entries;

/// <summary>Accounts, requests and reads shared by the brewer registration tests (contracts/rest-api.md §Brewer
/// registration). Everything goes over HTTP with raw JSON, so the tests depend on the contract only.</summary>
internal static class EntriesApi
{
    internal sealed record Account(string Sub, string Email, bool EmailVerified = true);

    internal sealed record Competition(Guid Id, string Slug, string Name, Guid HoppyCategory, Guid DarkCategory);

    private static readonly string[] HoppyStyles = ["21A"];
    private static readonly string[] DarkStyles = ["20C"];

    internal static Account NewAccount(string prefix = "brewer")
    {
        var id = Guid.NewGuid().ToString("N");
        return new Account($"{prefix}-{id}", $"{prefix}-{id}@brew.example");
    }

    internal static HttpClient ClientFor(WebApplicationFactory<Program> factory, Account account, params string[] roles) =>
        Authorized(factory, TestJwtIssuer.IssueToken(
            account.Sub, account.Email, account.EmailVerified, name: null, roles.Length == 0 ? ["BREWER"] : roles));

    internal static HttpClient OrganizerClient(ApiFactory factory) =>
        Authorized(factory, TestJwtIssuer.IssueToken($"organizer-{Guid.NewGuid():N}", null, "ORGANIZER"));

    private static HttpClient Authorized(WebApplicationFactory<Program> factory, string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>A date relative to today, far enough from it that the time zone never matters.</summary>
    private static string Day(int offset) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(offset).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>A published competition with two categories of one style each: 21A and 20C.</summary>
    internal static async Task<Competition> PublishAsync(
        HttpClient organizer, int opensIn = -30, int closesIn = 30, int? entryLimit = null)
    {
        var token = TestContext.Current.CancellationToken;
        var name = $"Cata {Guid.NewGuid():N}";
        using var response = await organizer.PostAsJsonAsync(
            "/api/v1/competitions",
            new
            {
                name,
                venue = "Centro de Convenciones",
                startDate = Day(60),
                endDate = Day(62),
                registrationStart = Day(opensIn),
                registrationEnd = Day(closesIn),
                entryLimit,
            },
            token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await JsonAsync(response)).GetProperty("id").GetGuid();

        using var categories = await organizer.PutAsJsonAsync(
            $"/api/v1/competitions/{id}/categories",
            new
            {
                categories = new[]
                {
                    new { name = "Lupuladas", displayOrder = 0, styleCodes = HoppyStyles },
                    new { name = "Oscuras", displayOrder = 1, styleCodes = DarkStyles },
                },
            },
            token);
        Assert.Equal(HttpStatusCode.OK, categories.StatusCode);
        var ids = (await JsonAsync(categories)).GetProperty("categories").EnumerateArray()
            .ToDictionary(c => c.GetProperty("name").GetString()!, c => c.GetProperty("id").GetGuid());

        using var published = await PublishableCompetition.TransitionStateAsync(organizer, id, "Active");
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        var detail = await GetJsonAsync(organizer, $"/api/v1/competitions/{id}");
        return new Competition(id, detail.GetProperty("slug").GetString()!, name, ids["Lupuladas"], ids["Oscuras"]);
    }

    internal static Dictionary<string, object?> Beer(Competition competition, string name = "Lupulo Feroz") => new()
    {
        ["beerName"] = name,
        ["categoryId"] = competition.HoppyCategory,
        ["styleCode"] = "21A",
        ["abvPercent"] = 6.2,
    };

    internal static Dictionary<string, object?> Brewer(string fullName = "Ana Gomez") => new()
    {
        ["fullName"] = fullName,
        ["acceMemberNumber"] = "1423",
        ["dateOfBirth"] = "1988-03-09",
        ["phone"] = "600111222",
    };

    internal static async Task<object> FormBodyAsync(
        HttpClient brewer, string slug, Dictionary<string, object?>[] beers, Dictionary<string, object?>? details = null,
        Guid? submissionId = null)
    {
        var version = (await FormAsync(brewer, slug)).GetProperty("consentVersion").GetString();
        return new
        {
            submissionId = submissionId ?? Guid.NewGuid(),
            brewer = details ?? Brewer(),
            beers,
            consent = new { accepted = true, version },
        };
    }

    internal static Task<HttpResponseMessage> GetFormAsync(HttpClient brewer, string slug) =>
        brewer.GetAsync(Urls.Rel($"/api/v1/competitions/by-slug/{slug}/entry-form"), TestContext.Current.CancellationToken);

    internal static Task<JsonElement> FormAsync(HttpClient brewer, string slug) =>
        GetJsonAsync(brewer, $"/api/v1/competitions/by-slug/{slug}/entry-form");

    internal static Task<HttpResponseMessage> PostAsync(HttpClient brewer, string slug, object body) =>
        brewer.PostAsJsonAsync($"/api/v1/competitions/by-slug/{slug}/entries", body, TestContext.Current.CancellationToken);

    internal static async Task<HttpResponseMessage> RegisterAsync(
        HttpClient brewer, string slug, Dictionary<string, object?>[] beers, Dictionary<string, object?>? details = null,
        Guid? submissionId = null) =>
        await PostAsync(brewer, slug, await FormBodyAsync(brewer, slug, beers, details, submissionId));

    internal static async Task RegisterOkAsync(
        HttpClient brewer, string slug, Dictionary<string, object?>[] beers, Dictionary<string, object?>? details = null)
    {
        using var response = await RegisterAsync(brewer, slug, beers, details);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    internal static async Task<List<(Guid Id, string? BeerName, string BlindCode)>> EntriesAsync(
        ApiFactory factory, Guid competitionId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var entries = await scope.ServiceProvider.GetTestDb().BeerEntries.AsNoTracking()
            .Where(e => e.CompetitionId == competitionId)
            .Select(e => new { e.Id, e.BeerName, e.BlindCode })
            .ToListAsync(TestContext.Current.CancellationToken);
        return [.. entries.Select(e => (e.Id, e.BeerName, e.BlindCode))];
    }

    internal static async Task<List<Participant>> ParticipantsAsync(ApiFactory factory, Guid competitionId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetTestDb().Participants.AsNoTracking()
            .Where(p => p.CompetitionId == competitionId)
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    internal static FakeEmailSender Emails(ApiFactory factory) =>
        (FakeEmailSender)factory.Services.GetRequiredService<IEmailSender>();

    /// <summary>Waits for every queued message to be handled, then asserts how many emails the address has received.</summary>
    internal static async Task AssertEmailCountAsync(ApiFactory factory, string email, int expected)
    {
        await EventualAssert.EqualAsync(
            expected, () => Task.FromResult(Emails(factory).SentCount(email)), $"emails sent to {email}");
        await EventualAssert.OutboxDrainedAsync(factory.ConnectionString);
        Assert.Equal(expected, Emails(factory).SentCount(email));
    }

    internal static async Task<JsonElement> GetJsonAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(Urls.Rel(path), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await JsonAsync(response);
    }

    internal static Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

    internal static async Task<JsonElement> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string type)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await JsonAsync(response);
        Assert.Equal($"urn:birrapoint:{type}", problem.GetProperty("type").GetString());
        return problem;
    }

    internal static async Task<IReadOnlyList<string>> AssertInvalidAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return [.. (await JsonAsync(response)).GetProperty("errors").EnumerateObject().Select(e => e.Name)];
    }

    internal static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind != JsonValueKind.Null ? value.GetString() : null;

    internal static IEnumerable<string> Keys(JsonElement element) =>
        element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal);
}
