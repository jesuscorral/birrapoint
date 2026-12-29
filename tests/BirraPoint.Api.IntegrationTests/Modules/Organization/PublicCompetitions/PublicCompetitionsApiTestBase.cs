using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Organization.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.PublicCompetitions;

/// <summary>Shared seeding for the anonymous public competition contract tests (contracts/rest-api.md §Public
/// competitions). Competitions are published over HTTP, as an organizer does it.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal",
    Justification = "Base class of public xUnit test classes; C# requires a base class to be at least as accessible as its derived classes.")]
public abstract class PublicCompetitionsApiTestBase(ApiFactory factory)
{
    private protected const string ListPath = "/api/v1/public/competitions";

    private protected ApiFactory Factory => factory;

    private protected HttpClient AnonymousClient() => factory.CreateClient();

    private protected HttpClient OrganizerClient(string sub)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestJwtIssuer.IssueToken(sub, null, "ORGANIZER"));
        return client;
    }

    /// <summary>A date relative to today, far enough from it that the time zone never matters.</summary>
    private protected static string Day(int offset) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(offset).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private protected static async Task<Guid> CreateDraftAsync(
        HttpClient organizer,
        string name,
        int opensIn = -30,
        int closesIn = 30,
        int startsIn = 60,
        int? entryLimit = null,
        string? description = null,
        string? logoUrl = null)
    {
        using var response = await organizer.PostAsJsonAsync(
            "/api/v1/competitions",
            new
            {
                name,
                venue = "Centro de Convenciones",
                startDate = Day(startsIn),
                endDate = Day(startsIn + 2),
                registrationStart = Day(opensIn),
                registrationEnd = Day(closesIn),
                entryLimit,
                description,
                logoUrl,
            },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return created.GetProperty("id").GetGuid();
    }

    private protected static async Task TransitionAsync(HttpClient organizer, Guid id, string target)
    {
        using var response = await PublishableCompetition.TransitionStateAsync(organizer, id, target);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private protected static string UniqueName(string prefix) => $"{prefix} {Guid.NewGuid():N}";

    /// <summary>One participant with one entry, enough to reach an entry limit of 1.</summary>
    private protected async Task SeedEntryAsync(Guid competitionId, string participantName, string email, string beerName)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        var participant = new Participant { CompetitionId = competitionId, Name = participantName, Email = email, KeycloakUserId = SeedAccount.For(email) };
        db.Participants.Add(participant);
        db.Organization.Add(new BeerEntry
        {
            CompetitionId = competitionId,
            ParticipantId = participant.Id,
            BeerName = beerName,
            StyleCode = "21A",
            BlindCode = $"B{Guid.NewGuid():N}"[..8],
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private protected static async Task<List<JsonElement>> ListAsync(HttpClient client)
    {
        using var response = await client.GetAsync(Urls.Rel(ListPath), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return [.. body.EnumerateArray()];
    }

    private protected static JsonElement Named(IEnumerable<JsonElement> items, string name) =>
        Assert.Single(items, c => c.GetProperty("name").GetString() == name);

    private protected static IEnumerable<string> Keys(JsonElement element) =>
        element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal);
}
