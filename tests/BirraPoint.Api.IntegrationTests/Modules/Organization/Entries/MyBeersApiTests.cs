using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.MyBeersApi;
using Competition = BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi.Competition;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Entries;

/// <summary>The brewer sees and corrects their beers (US62, US63, FR-262 to FR-270, FR-274).</summary>
public sealed class MyBeersApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly string[] OptionalTexts =
        ["brewDate", "bottlingDate", "malts", "hops", "yeast", "otherIngredients", "entryInstructions"];

    private static readonly string[] ChangedTexts =
        ["beerName", "categoryName", "styleCode", "brewDate", "bottlingDate", "malts", "hops", "yeast"];

    private static readonly string[] HoppyStyles = ["21A"];

    private static Dictionary<string, object?> FullBeer(Competition competition)
    {
        var beer = Beer(competition);
        beer["brewDate"] = "2026-03-01";
        beer["bottlingDate"] = "2026-03-20";
        beer["malts"] = "Pale";
        beer["hops"] = "Citra";
        beer["yeast"] = "US-05";
        beer["otherIngredients"] = "Avena";
        beer["entryInstructions"] = "Servir fria";
        beer["collaboratorEmails"] = new[] { "amiga@brew.example" };
        return beer;
    }

    private static void AssertNothingBlind(JsonElement body, IEnumerable<(Guid Id, string? BeerName, string BlindCode)> stored) =>
        Assert.All(stored, e => Assert.DoesNotContain(e.BlindCode, body.GetRawText(), StringComparison.Ordinal));

    [Fact]
    public async Task AnImportedBeerWithoutANameIsListedAndNeedsOneToBeSaved()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        var entryId = await ImportNamelessAsync(competition, account.Email);
        using var brewer = ClientFor(factory, account);
        // The first registration links the imported participant to the account (FR-247).
        await RegisterOneAsync(brewer, competition.Slug, Beer(competition));

        Assert.Null(Text(await MineAsync(brewer, entryId), "beerName"));
        var detail = await GetJsonAsync(brewer, $"{MinePath}/{entryId}");
        Assert.Null(Text(detail.GetProperty("entry"), "beerName"));

        var nameless = Change(competition, 0);
        nameless["beerName"] = null;
        using var refused = await PutAsync(brewer, entryId, nameless);
        Assert.Contains("beerName", await AssertInvalidAsync(refused));

        using var saved = await PutAsync(brewer, entryId, Change(competition, 0, "Con Nombre"));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal("Con Nombre", (await MineAsync(brewer, entryId)).GetProperty("beerName").GetString());

        await WithdrawOkAsync(brewer, entryId);
    }

    private async Task<Guid> ImportNamelessAsync(Competition competition, string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        var participant = new Participant { CompetitionId = competition.Id, Name = "Imported Name", Email = email };
        var entry = new BeerEntry
        {
            CompetitionId = competition.Id,
            ParticipantId = participant.Id,
            StyleCode = "21A",
            BlindCode = $"B{Guid.NewGuid():N}"[..8],
            CompetitionCategoryId = competition.HoppyCategory,
            AbvPercent = 6.2m,
        };
        db.Participants.Add(participant);
        db.BeerEntries.Add(entry);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return entry.Id;
    }

    [Fact]
    public async Task TheListGroupsTheBeersByCompetitionNewestFirstAndTheDetailCarriesTheForm()
    {
        using var organizer = OrganizerClient(factory);
        var older = await PublishAsync(organizer);
        var newer = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        Assert.Empty(await MineAsync(brewer));
        var first = await RegisterOneAsync(brewer, older.Slug, FullBeer(older));
        var second = await RegisterOneAsync(brewer, newer.Slug, Beer(newer, "Segunda"));
        var stored = (await EntriesAsync(factory, older.Id)).Concat(await EntriesAsync(factory, newer.Id)).ToList();

        var body = await GetJsonAsync(brewer, MinePath);

        AssertNothingBlind(body, stored);
        var groups = body.EnumerateArray().ToList();
        Assert.Equal([newer.Id, older.Id], groups.Select(g => g.GetProperty("competitionId").GetGuid()));
        var group = groups[1];
        Assert.Equal(["canAdd", "competitionId", "competitionName", "competitionSlug", "entries"], Keys(group));
        Assert.Equal((older.Name, older.Slug), (group.GetProperty("competitionName").GetString(), group.GetProperty("competitionSlug").GetString()));
        Assert.True(group.GetProperty("canAdd").GetBoolean());
        var entry = Assert.Single(group.GetProperty("entries").EnumerateArray());
        Assert.Equal(EntryKeys, Keys(entry));
        Assert.Equal(first, entry.GetProperty("id").GetGuid());
        Assert.Equal("Lupuladas", entry.GetProperty("categoryName").GetString());
        Assert.Equal("21A", entry.GetProperty("styleCode").GetString());
        Assert.False(string.IsNullOrWhiteSpace(entry.GetProperty("styleName").GetString()));
        Assert.Equal("Registered", entry.GetProperty("status").GetString());
        Assert.Null(Text(entry, "lockedReason"));
        Assert.Equal(6.2m, entry.GetProperty("abvPercent").GetDecimal());
        Assert.Equal(
            ["2026-03-01", "2026-03-20", "Pale", "Citra", "US-05", "Avena", "Servir fria"],
            OptionalTexts.Select(k => entry.GetProperty(k).GetString()));
        Assert.Equal(["amiga@brew.example"], entry.GetProperty("collaboratorEmails").EnumerateArray().Select(e => e.GetString()));

        var detail = await GetJsonAsync(brewer, $"{MinePath}/{second}");
        AssertNothingBlind(detail, stored);
        Assert.Equal(["categories", "categoryId", "competitionName", "competitionSlug", "entry", "limits"], Keys(detail));
        Assert.Equal(EntryKeys, Keys(detail.GetProperty("entry")));
        Assert.Equal(newer.HoppyCategory, detail.GetProperty("categoryId").GetGuid());
        var form = await FormAsync(brewer, newer.Slug);
        Assert.Equal(form.GetProperty("categories").GetRawText(), detail.GetProperty("categories").GetRawText());
        Assert.Equal(form.GetProperty("limits").GetRawText(), detail.GetProperty("limits").GetRawText());
    }

    [Fact]
    public async Task EveryFieldIsReplacedTheBlindCodeStaysAndOnlyFieldNamesAreAudited()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        using var brewer = ClientFor(factory, account);
        var id = await RegisterOneAsync(brewer, competition.Slug, FullBeer(competition));
        var before = Assert.Single(await EntriesAsync(factory, competition.Id));
        var version = await VersionAsync(brewer, id);
        var change = Change(competition, version, "Noche Cerrada");
        change["categoryId"] = competition.DarkCategory;
        change["styleCode"] = "20C";
        change["abvPercent"] = 9.5;
        change["brewDate"] = "2026-04-01";
        change["bottlingDate"] = "2026-04-20";
        change["malts"] = "Chocolate";
        change["hops"] = "Saaz";
        change["yeast"] = "S-04";
        change["collaboratorEmails"] = new[] { "otra@brew.example" };
        // otherIngredients and entryInstructions are left out: every field is replaced.

        using var response = await PutAsync(brewer, id, change);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = await JsonAsync(response);
        Assert.Equal(EntryKeys, Keys(saved));
        Assert.True(saved.GetProperty("version").GetInt32() > version);
        var entry = await MineAsync(brewer, id);
        Assert.Equal(
            ["Noche Cerrada", "Oscuras", "20C", "2026-04-01", "2026-04-20", "Chocolate", "Saaz", "S-04"],
            ChangedTexts.Select(k => entry.GetProperty(k).GetString()));
        Assert.Equal(9.5m, entry.GetProperty("abvPercent").GetDecimal());
        Assert.Null(Text(entry, "otherIngredients"));
        Assert.Null(Text(entry, "entryInstructions"));
        Assert.Equal(["otra@brew.example"], entry.GetProperty("collaboratorEmails").EnumerateArray().Select(e => e.GetString()));
        var after = Assert.Single(await EntriesAsync(factory, competition.Id));
        Assert.Equal(before.BlindCode, after.BlindCode);
        AssertNothingBlind(saved, [after]);

        await using var scope = factory.Services.CreateAsyncScope();
        var audit = Assert.Single(await scope.ServiceProvider.GetTestDb().AuditLogs.AsNoTracking()
            .Where(a => a.EntityId == id.ToString())
            .ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(account.Sub, audit.ActorUserId);
        Assert.Contains("beerName", audit.DataJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("@brew.example", audit.DataJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Noche Cerrada", audit.DataJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WrongDataChangesNothingAndNamesEachField()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var id = await RegisterOneAsync(brewer, competition.Slug, Beer(competition));
        var version = await VersionAsync(brewer, id);
        var wrong = Change(competition, version, string.Empty);
        wrong["abvPercent"] = 4.555m;
        wrong["brewDate"] = "2026-03-20";
        wrong["bottlingDate"] = "2026-03-01";
        wrong["malts"] = new string('x', 1001);
        wrong["collaboratorEmails"] = new[] { "amiga@brew.example", "no-es-un-correo" };
        var outside = Change(competition, version);
        outside["styleCode"] = "20C";
        using var categories = await organizer.PutAsJsonAsync(
            $"/api/v1/competitions/{competition.Id}/categories",
            new { categories = new[] { new { name = "Lupuladas", displayOrder = 0, styleCodes = HoppyStyles } } },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, categories.StatusCode);
        var removed = Change(competition, version);
        removed["categoryId"] = competition.DarkCategory;
        removed["styleCode"] = "20C";

        using var fields = await PutAsync(brewer, id, wrong);
        using var style = await PutAsync(brewer, id, outside);
        using var category = await PutAsync(brewer, id, removed);

        Assert.Equal(
            ["abvPercent", "beerName", "bottlingDate", "collaboratorEmails[1]", "malts"],
            (await AssertInvalidAsync(fields)).Order(StringComparer.Ordinal));
        Assert.Contains("styleCode", await AssertInvalidAsync(style));
        Assert.Contains("categoryId", await AssertInvalidAsync(category));
        Assert.Equal(version, await VersionAsync(brewer, id));
        Assert.Equal("Lupulo Feroz", (await StoredAsync(factory, id)).BeerName);
    }

    [Fact]
    public async Task ASaveBasedOnOldDataIsRefusedAndOverwritesNothing()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var id = await RegisterOneAsync(brewer, competition.Slug, Beer(competition));
        var version = await VersionAsync(brewer, id);
        using var first = await PutAsync(brewer, id, Change(competition, version, "Primera"));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        using var second = await PutAsync(brewer, id, Change(competition, version, "Segunda"));

        await AssertProblemAsync(second, HttpStatusCode.Conflict, "concurrent-edit");
        Assert.Equal("Primera", (await StoredAsync(factory, id)).BeerName);
        var current = await VersionAsync(brewer, id);
        using var reloaded = await PutAsync(brewer, id, Change(competition, current, "Segunda"));
        Assert.Equal(HttpStatusCode.OK, reloaded.StatusCode);
    }

    [Fact]
    public async Task TheBestOfShowMarkFollowsACollaboratorWhoIsAJudge()
    {
        var token = TestContext.Current.CancellationToken;
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var id = await RegisterOneAsync(brewer, competition.Slug, Beer(competition));
        var judgeEmail = $"juez-{Guid.NewGuid():N}@brew.example";
        await using (var seed = factory.Services.CreateAsyncScope())
        {
            var db = seed.ServiceProvider.GetTestDb();
            db.Judges.Add(new Judge { CompetitionId = competition.Id, Email = judgeEmail, DisplayName = "Juez", KeycloakUserId = $"kc-{Guid.NewGuid():N}" });
            await db.SaveChangesAsync(token);
        }

        async Task<bool> MarkAfterAsync(string[] collaborators)
        {
            var change = Change(competition, await VersionAsync(brewer, id));
            change["collaboratorEmails"] = collaborators;
            using var response = await PutAsync(brewer, id, change);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.DoesNotContain("notValidForBos", (await JsonAsync(response)).GetRawText(), StringComparison.OrdinalIgnoreCase);
            var listed = await GetJsonAsync(organizer, $"/api/v1/competitions/{competition.Id}/entries");
            return Assert.Single(listed.EnumerateArray()).GetProperty("notValidForBos").GetBoolean();
        }

        Assert.True(await MarkAfterAsync([judgeEmail]));
        Assert.False(await MarkAfterAsync([]));
    }
}
