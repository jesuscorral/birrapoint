using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.TestHost;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Competitions.Features.ChangeCompetitionState;

/// <summary>Publishing a competition, the <c>Draft → Active</c> transition (FR-183 to FR-185, US46).</summary>
public sealed class PublishCompetitionApiTests(ApiFactory factory) : CompetitionsApiTestBase(factory), IClassFixture<ApiFactory>
{
    private static readonly string[] AllMissing = ["categories", "registrationEnd", "registrationStart"];

    private const int ConcurrentPublications = 10;

    [Fact]
    public async Task PublishingAnIncompleteDraftReturns409ListingEveryMissingItemAndStaysDraft()
    {
        using var client = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var id = await CreateAsync(client, UniqueName("Incompleta"), withWindow: false);

        using var response = await PublishAsync(client, id);

        await AssertPublicationIncompleteAsync(response, AllMissing);
        var detail = await GetAsync(client, id);
        Assert.Equal("Draft", detail.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("slug").ValueKind);
    }

    [Fact]
    public async Task PublishingWithAWindowButNoCategoryNamesOnlyTheCategories()
    {
        using var client = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var id = await CreateAsync(client, UniqueName("SinCategorias"), withWindow: true);

        using var response = await PublishAsync(client, id);

        await AssertPublicationIncompleteAsync(response, ["categories"]);
    }

    [Fact]
    public async Task PublishingAssignsASlugDerivedFromTheNameThatListAndDetailReturn()
    {
        using var client = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var id = await CreateAsync(client, $"Cerveza Ñandú: ¡Edición! {suffix}", withWindow: true);

        await AssertPublishedAsync(client, id);

        var expected = $"cerveza-nandu-edicion-{suffix}";
        Assert.Equal(expected, (await GetAsync(client, id)).GetProperty("slug").GetString());
        var list = await client.GetFromJsonAsync<JsonElement>(Urls.Rel("/api/v1/competitions"), TestContext.Current.CancellationToken);
        var item = Assert.Single(list.EnumerateArray(), c => c.GetProperty("id").GetGuid() == id);
        Assert.Equal(expected, item.GetProperty("slug").GetString());
    }

    [Fact]
    public async Task TwoCompetitionsWithTheSameNameGetDifferentSlugs()
    {
        using var client = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var name = UniqueName("Gemela");
        var first = await CreateAsync(client, name, withWindow: true);
        var second = await CreateAsync(client, name, withWindow: true);

        await AssertPublishedAsync(client, first);
        await AssertPublishedAsync(client, second);

        var firstSlug = (await GetAsync(client, first)).GetProperty("slug").GetString();
        var secondSlug = (await GetAsync(client, second)).GetProperty("slug").GetString();
        Assert.Equal($"{firstSlug}-2", secondSlug);
    }

    [Fact]
    public async Task SameNamedCompetitionsPublishedAtOnceAllSucceedWithDifferentSlugs()
    {
        using var client = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var name = UniqueName("Simultanea");
        var ids = new List<Guid>();
        for (var i = 0; i < ConcurrentPublications; i++)
        {
            ids.Add(await CreatePublishableAsync(client, name));
        }

        var responses = await PublishConcurrentlyAsync(client, ids);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var slugs = new List<string?>();
        foreach (var id in ids)
        {
            slugs.Add((await GetAsync(client, id)).GetProperty("slug").GetString());
        }

        Assert.Equal(ConcurrentPublications, slugs.Distinct().Count());
    }

    [Fact]
    public async Task OneCompetitionPublishedByConcurrentRequestsSucceedsOnce()
    {
        using var client = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var id = await CreatePublishableAsync(client, UniqueName("Repetida"));

        var responses = await PublishConcurrentlyAsync(client, Enumerable.Repeat(id, ConcurrentPublications));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        var losers = responses.Where(r => r.StatusCode != HttpStatusCode.OK).ToList();
        foreach (var loser in losers)
        {
            Assert.Equal(HttpStatusCode.Conflict, loser.StatusCode);
            var problem = await loser.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
            Assert.Equal("urn:birrapoint:invalid-state-transition", problem.GetProperty("type").GetString());
        }
    }

    [Fact]
    public async Task RenamingAPublishedCompetitionKeepsItsSlug()
    {
        using var client = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var id = await CreateAsync(client, UniqueName("Original"), withWindow: true);
        await AssertPublishedAsync(client, id);
        var slug = (await GetAsync(client, id)).GetProperty("slug").GetString();
        Assert.False(string.IsNullOrEmpty(slug));

        using var renamed = await UpdateAsync(client, id, UniqueName("Renombrada"), "2026-05-01", "2026-07-31");

        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal(slug, (await GetAsync(client, id)).GetProperty("slug").GetString());
    }

    [Fact]
    public async Task APublishedCompetitionAllowsMovingItsRegistrationDatesButNotRemovingThem()
    {
        using var client = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var name = UniqueName("Fechas");
        var id = await CreateAsync(client, name, withWindow: true);
        await AssertPublishedAsync(client, id);

        using var moved = await UpdateAsync(client, id, name, "2026-05-15", "2026-07-15");
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);

        using var cleared = await UpdateAsync(client, id, name, "2026-05-15", null);
        await AssertPublicationIncompleteAsync(cleared, ["registrationEnd"]);
        Assert.Equal("2026-07-15", (await GetAsync(client, id)).GetProperty("registrationEnd").GetString());
    }

    private static string UniqueName(string prefix) => $"{prefix} {Guid.NewGuid():N}";

    private static async Task<Guid> CreateAsync(HttpClient client, string name, bool withWindow)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/v1/competitions",
            Payload(name, withWindow ? PublishableCompetition.RegistrationStart : null, withWindow ? PublishableCompetition.RegistrationEnd : null),
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return created.GetProperty("id").GetGuid();
    }

    private static object Payload(string name, string? registrationStart, string? registrationEnd) => new
    {
        name,
        venue = "Centro de Convenciones",
        startDate = "2026-08-01",
        endDate = "2026-08-03",
        registrationStart,
        registrationEnd,
    };

    private static Task<HttpResponseMessage> UpdateAsync(
        HttpClient client, Guid id, string name, string? registrationStart, string? registrationEnd) =>
        client.PutAsJsonAsync(
            $"/api/v1/competitions/{id}", Payload(name, registrationStart, registrationEnd), TestContext.Current.CancellationToken);

    private static async Task<Guid> CreatePublishableAsync(HttpClient client, string name)
    {
        var id = await CreateAsync(client, name, withWindow: true);
        await PublishableCompetition.EnsureStyleCategoryAsync(client, id);
        return id;
    }

    /// <summary>Holds every publication back until all are queued, then releases them together.</summary>
    private static async Task<HttpResponseMessage[]> PublishConcurrentlyAsync(HttpClient client, IEnumerable<Guid> ids)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = ids.Select(async id =>
        {
            await start.Task;
            return await PublishAsync(client, id);
        }).ToList();
        start.SetResult();
        return await Task.WhenAll(tasks);
    }

    /// <summary>Publishes without adding anything to the competition first.</summary>
    private static Task<HttpResponseMessage> PublishAsync(HttpClient client, Guid id) =>
        client.PostAsJsonAsync($"/api/v1/competitions/{id}/state", new { target = "Active" }, TestContext.Current.CancellationToken);

    private static async Task AssertPublishedAsync(HttpClient client, Guid id)
    {
        using var response = await PublishableCompetition.TransitionStateAsync(client, id, "Active");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static Task<JsonElement> GetAsync(HttpClient client, Guid id) =>
        client.GetFromJsonAsync<JsonElement>(Urls.Rel($"/api/v1/competitions/{id}"), TestContext.Current.CancellationToken);

    private static async Task AssertPublicationIncompleteAsync(HttpResponseMessage response, string[] missing)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("urn:birrapoint:publication-incomplete", problem.GetProperty("type").GetString());
        Assert.Equal(missing, problem.GetProperty("missing").EnumerateArray().Select(m => m.GetString()!).Order(StringComparer.Ordinal));
    }
}
