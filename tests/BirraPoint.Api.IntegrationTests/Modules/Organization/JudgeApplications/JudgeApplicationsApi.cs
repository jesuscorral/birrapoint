using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Organization.Domain;
using BuildingBlocks.EmailSender;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications;

/// <summary>Accounts, requests and reads shared by the judge application tests (contracts/rest-api.md §Judge
/// applications). Everything goes over HTTP with raw JSON, so the tests depend on the contract only.</summary>
internal static class JudgeApplicationsApi
{
    internal sealed record Account(string Sub, string Email, string Name, bool EmailVerified = true);

    internal sealed record Competition(Guid Id, string Slug, string Name);

    internal static readonly object EmptyProfile = new { };

    internal static Account NewAccount(string prefix = "judge")
    {
        var id = Guid.NewGuid().ToString("N");
        return new Account($"{prefix}-{id}", $"{prefix}-{id}@brew.example", $"Juez {id[..8]}");
    }

    internal static HttpClient ClientFor(ApiFactory factory, Account account, params string[] roles) =>
        Authorized(factory, TestJwtIssuer.IssueToken(
            account.Sub, account.Email, account.EmailVerified, account.Name, roles.Length == 0 ? ["JUDGE"] : roles));

    internal static HttpClient OrganizerClient(ApiFactory factory, string? sub = null) =>
        Authorized(factory, TestJwtIssuer.IssueToken(sub ?? $"organizer-{Guid.NewGuid():N}", null, "ORGANIZER"));

    private static HttpClient Authorized(ApiFactory factory, string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>A date relative to today, far enough from it that the time zone never matters.</summary>
    private static string Day(int offset) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(offset).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static async Task<Competition> PublishAsync(
        HttpClient organizer, int opensIn = -30, int closesIn = 30, int? entryLimit = null)
    {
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
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await JsonAsync(response)).GetProperty("id").GetGuid();
        await TransitionAsync(organizer, id, "Active");
        var detail = await GetJsonAsync(organizer, $"/api/v1/competitions/{id}");
        return new Competition(id, detail.GetProperty("slug").GetString()!, name);
    }

    internal static async Task TransitionAsync(HttpClient organizer, Guid competitionId, string target)
    {
        using var response = await PublishableCompetition.TransitionStateAsync(organizer, competitionId, target);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    internal static Task<HttpResponseMessage> GetFormAsync(HttpClient judge, string slug) =>
        judge.GetAsync(Urls.Rel($"/api/v1/competitions/by-slug/{slug}/judge-application"), TestContext.Current.CancellationToken);

    internal static async Task<JsonElement> FormAsync(HttpClient judge, string slug) =>
        await GetJsonAsync(judge, $"/api/v1/competitions/by-slug/{slug}/judge-application");

    internal static Task<HttpResponseMessage> ApplyAsync(HttpClient judge, string slug, object? profile = null) =>
        judge.PostAsJsonAsync(
            $"/api/v1/competitions/by-slug/{slug}/judge-applications",
            profile ?? EmptyProfile,
            TestContext.Current.CancellationToken);

    internal static async Task<Guid> ApplyOkAsync(HttpClient judge, string slug, object? profile = null)
    {
        using var response = await ApplyAsync(judge, slug, profile);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await JsonAsync(response)).GetProperty("id").GetGuid();
    }

    internal static Task<HttpResponseMessage> ListMineAsync(HttpClient judge) =>
        judge.GetAsync(Urls.Rel("/api/v1/me/judge-applications"), TestContext.Current.CancellationToken);

    internal static async Task<List<JsonElement>> MineAsync(HttpClient judge) =>
        [.. (await GetJsonAsync(judge, "/api/v1/me/judge-applications")).EnumerateArray()];

    internal static Task<HttpResponseMessage> WithdrawAsync(HttpClient judge, Guid applicationId) =>
        judge.PostAsync(
            Urls.Rel($"/api/v1/me/judge-applications/{applicationId}/withdraw"), null, TestContext.Current.CancellationToken);

    internal static Task<HttpResponseMessage> ListAsync(HttpClient organizer, Guid competitionId) =>
        organizer.GetAsync(
            Urls.Rel($"/api/v1/competitions/{competitionId}/judge-applications"), TestContext.Current.CancellationToken);

    internal static async Task<List<JsonElement>> ApplicationsAsync(HttpClient organizer, Guid competitionId) =>
        [.. (await GetJsonAsync(organizer, $"/api/v1/competitions/{competitionId}/judge-applications")).EnumerateArray()];

    internal static Task<HttpResponseMessage> DecideAsync(
        HttpClient organizer, Guid competitionId, Guid applicationId, string decision) =>
        organizer.PostAsJsonAsync(
            $"/api/v1/competitions/{competitionId}/judge-applications/{applicationId}/decision",
            new { decision },
            TestContext.Current.CancellationToken);

    internal static async Task DecideOkAsync(HttpClient organizer, Guid competitionId, Guid applicationId, string decision)
    {
        using var response = await DecideAsync(organizer, competitionId, applicationId, decision);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    internal static async Task<List<JsonElement>> JudgesAsync(HttpClient organizer, Guid competitionId) =>
        [.. (await GetJsonAsync(organizer, $"/api/v1/competitions/{competitionId}/judges")).EnumerateArray()];

    internal static async Task<Guid> JudgeIdAsync(HttpClient organizer, Guid competitionId, string email) =>
        Assert.Single(await JudgesAsync(organizer, competitionId), j => j.GetProperty("email").GetString() == email)
            .GetProperty("id").GetGuid();

    internal static Task<HttpResponseMessage> CreateTableAsync(
        HttpClient organizer, Guid competitionId, string name, params Guid[] judgeIds) =>
        organizer.PostAsJsonAsync(
            $"/api/v1/competitions/{competitionId}/tables",
            new { name, judgeIds, beerEntryIds = Array.Empty<Guid>() },
            TestContext.Current.CancellationToken);

    internal static async Task<Guid> SeedEntryAsync(
        ApiFactory factory, Guid competitionId, string ownerEmail, params string[] collaboratorEmails)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        var participant = await db.Participants.FirstOrDefaultAsync(
            p => p.CompetitionId == competitionId && p.Email == ownerEmail, TestContext.Current.CancellationToken);
        if (participant is null)
        {
            participant = new Participant { CompetitionId = competitionId, Name = "Entrant", Email = ownerEmail, KeycloakUserId = SeedAccount.For(ownerEmail) };
            db.Participants.Add(participant);
        }

        var entry = new BeerEntry
        {
            CompetitionId = competitionId,
            ParticipantId = participant.Id,
            BeerName = "Beer",
            StyleCode = "21A",
            BlindCode = $"B{Guid.NewGuid():N}"[..8],
        };
        foreach (var email in collaboratorEmails)
        {
            entry.Collaborators.Add(new EntryCollaborator { Email = email });
        }

        db.BeerEntries.Add(entry);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return entry.Id;
    }

    internal static async Task<bool> NotValidForBosAsync(ApiFactory factory, Guid entryId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        return await db.BeerEntries.AsNoTracking().Where(e => e.Id == entryId).Select(e => e.NotValidForBos)
            .SingleAsync(TestContext.Current.CancellationToken);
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

    /// <summary>The string value of a property, or <see langword="null"/> when it is absent or JSON null.</summary>
    internal static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind != JsonValueKind.Null ? value.GetString() : null;

    internal static bool Has(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind != JsonValueKind.Null;

    internal static IEnumerable<string> Keys(JsonElement element) =>
        element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal);
}
