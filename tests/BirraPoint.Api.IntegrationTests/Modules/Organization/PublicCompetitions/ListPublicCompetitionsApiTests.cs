using BirraPoint.Api.IntegrationTests.TestHost;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.PublicCompetitions;

/// <summary>GET /public/competitions, without a token (US47, FR-187, FR-189, FR-190).</summary>
public sealed class ListPublicCompetitionsApiTests(ApiFactory factory) : PublicCompetitionsApiTestBase(factory), IClassFixture<ApiFactory>
{
    private static readonly string[] ListFields =
    [
        "endDate", "logoUrl", "name", "registrationEnd", "registrationStart", "registrationState", "slug", "startDate", "venue",
    ];

    private static readonly string[] StateOrder = ["Open", "Upcoming", "Full", "Closed"];

    [Fact]
    public async Task ListsActiveAndLaterWithTheirRegistrationStateAndNeverADraft()
    {
        using var organizer = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var draft = UniqueName("Borrador");
        await CreateDraftAsync(organizer, draft);
        var upcoming = await PublishAsync(organizer, "Proxima", opensIn: 10, closesIn: 30);
        var open = await PublishAsync(organizer, "Abierta");
        var closed = await PublishAsync(organizer, "Cerrada", opensIn: -60, closesIn: -10);
        var full = await PublishAsync(organizer, "Completa", entryLimit: 1);
        await SeedEntryAsync(full.Id, "Ana Participante", $"{Guid.NewGuid():N}@brew.example", "Secreta");
        var evaluating = await PublishAsync(organizer, "Evaluando");
        await TransitionAsync(organizer, evaluating.Id, "InEvaluation");
        var finalized = await PublishAsync(organizer, "Finalizada");
        await TransitionAsync(organizer, finalized.Id, "InEvaluation");
        await TransitionAsync(organizer, finalized.Id, "Finalized");

        using var anonymous = AnonymousClient();
        var items = await ListAsync(anonymous);

        Assert.DoesNotContain(items, c => c.GetProperty("name").GetString() == draft);
        string State(string name) => Named(items, name).GetProperty("registrationState").GetString()!;
        Assert.Equal("Upcoming", State(upcoming.Name));
        Assert.Equal("Open", State(open.Name));
        Assert.Equal("Closed", State(closed.Name));
        Assert.Equal("Full", State(full.Name));
        Assert.Equal("Closed", State(evaluating.Name));
        Assert.Equal("Closed", State(finalized.Name));
    }

    [Fact]
    public async Task OrdersByRegistrationStateThenByStartDate()
    {
        using var organizer = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        await PublishAsync(organizer, "Cerrada", opensIn: -60, closesIn: -10, startsIn: 1);
        await PublishAsync(organizer, "Proxima", opensIn: 10, closesIn: 30, startsIn: 2);
        var late = await PublishAsync(organizer, "AbiertaTarde", startsIn: 90);
        var early = await PublishAsync(organizer, "AbiertaPronto", startsIn: 45);

        using var anonymous = AnonymousClient();
        var items = await ListAsync(anonymous);

        var keys = items.Select(c => (
            Rank: Array.IndexOf(StateOrder, c.GetProperty("registrationState").GetString()),
            Start: c.GetProperty("startDate").GetString())).ToList();
        Assert.Equal(keys.OrderBy(k => k.Rank).ThenBy(k => k.Start, StringComparer.Ordinal), keys);
        var names = items.Select(c => c.GetProperty("name").GetString()).ToList();
        Assert.True(names.IndexOf(early.Name) < names.IndexOf(late.Name), "The earlier start date must be listed first.");
    }

    [Fact]
    public async Task EveryItemCarriesExactlyTheListedFields()
    {
        using var organizer = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var published = await PublishAsync(organizer, "Campos");

        using var anonymous = AnonymousClient();
        var item = Named(await ListAsync(anonymous), published.Name);

        Assert.Equal(ListFields, Keys(item));
    }

    [Fact]
    public async Task TheLogoIsReturnedOnlyWhenItIsAnHttpsAddress()
    {
        using var organizer = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var secure = await PublishAsync(organizer, "LogoSeguro", logoUrl: "https://example.test/logo.png");
        var insecure = await PublishAsync(organizer, "LogoInseguro", logoUrl: "http://example.test/logo.png");

        using var anonymous = AnonymousClient();
        var items = await ListAsync(anonymous);

        Assert.Equal("https://example.test/logo.png", Named(items, secure.Name).GetProperty("logoUrl").GetString());
        Assert.Null(Named(items, insecure.Name).GetProperty("logoUrl").GetString());
    }

    private static async Task<(Guid Id, string Name)> PublishAsync(
        HttpClient organizer,
        string prefix,
        int opensIn = -30,
        int closesIn = 30,
        int startsIn = 60,
        int? entryLimit = null,
        string? logoUrl = null)
    {
        var name = UniqueName(prefix);
        var id = await CreateDraftAsync(organizer, name, opensIn, closesIn, startsIn, entryLimit, logoUrl: logoUrl);
        await TransitionAsync(organizer, id, "Active");
        return (id, name);
    }
}
