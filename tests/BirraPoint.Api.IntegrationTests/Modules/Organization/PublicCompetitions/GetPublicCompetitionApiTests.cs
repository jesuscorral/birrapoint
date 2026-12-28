using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.TestHost;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.PublicCompetitions;

/// <summary>GET /public/competitions/{slug}, without a token (US48, FR-188, FR-190).</summary>
public sealed class GetPublicCompetitionApiTests(ApiFactory factory) : PublicCompetitionsApiTestBase(factory), IClassFixture<ApiFactory>
{
    private static readonly string[] DarkStyles = ["20C"];
    private static readonly string[] HoppyStyles = ["21A"];

    private static readonly string[] DetailFields =
    [
        "categories", "description", "endDate", "entryLimit", "logoUrl", "name", "pricePerBeerCents", "registrationEnd", "registrationStart",
        "registrationState", "slug", "startDate", "venue",
    ];

    [Fact]
    public async Task ReturnsExactlyTheListedFieldsWithCategoriesAndStyleNames()
    {
        using var organizer = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var name = UniqueName("Detalle");
        var id = await CreateDraftAsync(organizer, name, entryLimit: 50, description: "Cata a ciegas.");
        using var categories = await organizer.PutAsJsonAsync(
            $"/api/v1/competitions/{id}/categories",
            new
            {
                categories = new[]
                {
                    new { name = "Oscuras", displayOrder = 1, styleCodes = DarkStyles },
                    new { name = "Lupuladas", displayOrder = 0, styleCodes = HoppyStyles },
                },
            },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, categories.StatusCode);
        await TransitionAsync(organizer, id, "Active");
        var style = await organizer.GetFromJsonAsync<JsonElement>(Urls.Rel("/api/v1/styles/21A"), TestContext.Current.CancellationToken);

        using var anonymous = AnonymousClient();
        var detail = await DetailAsync(anonymous, name);

        Assert.Equal(DetailFields, Keys(detail));
        Assert.Equal("Cata a ciegas.", detail.GetProperty("description").GetString());
        Assert.Equal(50, detail.GetProperty("entryLimit").GetInt32());
        Assert.Equal("Open", detail.GetProperty("registrationState").GetString());
        var returned = detail.GetProperty("categories").EnumerateArray().ToList();
        Assert.Equal(["Lupuladas", "Oscuras"], returned.Select(c => c.GetProperty("name").GetString()));
        Assert.Equal(["name", "styles"], Keys(returned[0]));
        var returnedStyle = Assert.Single(returned[0].GetProperty("styles").EnumerateArray());
        Assert.Equal(["code", "name"], Keys(returnedStyle));
        Assert.Equal("21A", returnedStyle.GetProperty("code").GetString());
        Assert.Equal(style.GetProperty("name").GetString(), returnedStyle.GetProperty("name").GetString());
    }

    [Fact]
    public async Task AFullCompetitionSaysSoWithoutRevealingWhoEnteredOrHowMany()
    {
        var organizerSub = $"organizer-{Guid.NewGuid():N}";
        using var organizer = OrganizerClient(organizerSub);
        var name = UniqueName("Llena");
        var id = await CreateDraftAsync(organizer, name, entryLimit: 1);
        await TransitionAsync(organizer, id, "Active");
        var email = $"{Guid.NewGuid():N}@brew.example";
        await SeedEntryAsync(id, "Participante Oculto", email, "Cerveza Oculta");

        using var anonymous = AnonymousClient();
        var detail = await DetailAsync(anonymous, name);

        Assert.Equal("Full", detail.GetProperty("registrationState").GetString());
        Assert.Equal(DetailFields, Keys(detail));
        var raw = detail.GetRawText();
        foreach (var secret in new[] { "Participante Oculto", "Cerveza Oculta", email, organizerSub, id.ToString() })
        {
            Assert.DoesNotContain(secret, raw, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task AnUnknownSlugAndADraftGiveTheSameNotFoundAnswer()
    {
        using var organizer = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var suffix = Guid.NewGuid().ToString("N");
        var draftId = await CreateDraftAsync(organizer, $"Secreta {suffix}");

        using var anonymous = AnonymousClient();
        var unknown = await NotFoundBodyAsync(anonymous, $"no-existe-{Guid.NewGuid():N}");

        // The draft has no slug: neither the one its name would get nor its id may reveal that it exists.
        Assert.Equal(unknown, await NotFoundBodyAsync(anonymous, $"secreta-{suffix}"));
        Assert.Equal(unknown, await NotFoundBodyAsync(anonymous, draftId.ToString()));
    }

    /// <summary>The detail of the listed competition with this name, reached through its slug as a visitor does.</summary>
    private static async Task<JsonElement> DetailAsync(HttpClient anonymous, string name)
    {
        var slug = Named(await ListAsync(anonymous), name).GetProperty("slug").GetString();
        using var response = await anonymous.GetAsync(Urls.Rel($"{ListPath}/{slug}"), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
    }

    /// <summary>The 404 body without the per-request trace id.</summary>
    private static async Task<string> NotFoundBodyAsync(HttpClient anonymous, string slug)
    {
        using var response = await anonymous.GetAsync(Urls.Rel($"{ListPath}/{slug}"), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        if (body.Length == 0)
        {
            return body;
        }

        using var document = JsonDocument.Parse(body);
        return string.Join(';', document.RootElement.EnumerateObject()
            .Where(p => p.Name != "traceId")
            .Select(p => $"{p.Name}={p.Value}"));
    }
}
