using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.TestHost;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Competitions.Features.SetCompetitionCategories;

/// <summary>FR-250: replacing the categories of a competition keeps the beers already registered.</summary>
public sealed class CategoriesWithEntriesApiTests(ApiFactory factory) : CompetitionsApiTestBase(factory), IClassFixture<ApiFactory>
{
    private readonly ContractSeeder _seed = new(factory.Services);

    private static object Category(string name, int order, params string[] styleCodes) =>
        new { name, displayOrder = order, styleCodes };

    private static async Task<HttpResponseMessage> PutAsync(HttpClient client, Guid competitionId, params object[] categories) =>
        await client.PutAsJsonAsync(
            $"/api/v1/competitions/{competitionId}/categories", new { categories }, TestContext.Current.CancellationToken);

    private static async Task<List<(Guid Id, string Name, List<string> Styles)>> ReadAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return [.. body.GetProperty("categories").EnumerateArray().Select(c => (
            c.GetProperty("id").GetGuid(),
            c.GetProperty("name").GetString()!,
            c.GetProperty("styleCodes").EnumerateArray().Select(s => s.GetString()!).Order(StringComparer.Ordinal).ToList()))];
    }

    private async Task<(HttpClient Client, Guid CompetitionId, Guid Classic)> CompetitionWithAnEntryAsync()
    {
        var client = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var competitionId = await CreateCompetitionAsync(client, "InUse");
        using var response = await PutAsync(client, competitionId, Category("Classic", 0, "21A", "1A"), Category("Dark", 1, "15B"));
        var classic = (await ReadAsync(response)).Single(c => c.Name == "Classic").Id;
        await _seed.EntryAsync(
            competitionId, $"owner-{Guid.NewGuid():N}@brew.example", configure: e => e.CompetitionCategoryId = classic);
        return (client, competitionId, classic);
    }

    [Fact]
    public async Task ACategoryThatKeepsItsNameKeepsItsIdWhileOthersAreAddedRemovedAndRestyled()
    {
        var (client, competitionId, classic) = await CompetitionWithAnEntryAsync();
        using var _ = client;

        // "Dark" has no beers, so it can go; its style moves to "Classic", which drops its unused style, and "Hoppy" is new.
        using var response = await PutAsync(client, competitionId, Category("Classic", 1, "21A", "15B"), Category("Hoppy", 0, "21B"));
        var categories = await ReadAsync(response);

        Assert.Equal(["Hoppy", "Classic"], categories.Select(c => c.Name));
        Assert.Equal(classic, categories[1].Id);
        Assert.Equal(["15B", "21A"], categories[1].Styles);
    }

    [Theory]
    [InlineData("Renamed", "21A")]
    [InlineData("Classic", "1A")]
    public async Task LosingACategoryOrAStyleThatHasBeersIsRefusedNamingTheCategory(string name, string keptStyle)
    {
        var (client, competitionId, _) = await CompetitionWithAnEntryAsync();
        using var __ = client;

        using var response = await PutAsync(client, competitionId, Category(name, 0, keptStyle));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("urn:birrapoint:category-in-use", problem.GetProperty("type").GetString());
        Assert.Equal(["Classic"], problem.GetProperty("categories").EnumerateArray().Select(c => c.GetString()));
    }

    [Fact]
    public async Task AStyleWithBeersCannotMoveToAnotherCategory()
    {
        var (client, competitionId, _) = await CompetitionWithAnEntryAsync();
        using var __ = client;

        using var response = await PutAsync(client, competitionId, Category("Classic", 0, "1A"), Category("Dark", 1, "21A"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }
}
