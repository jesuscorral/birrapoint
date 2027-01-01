using System.Net;
using System.Net.Http.Json;
using BirraPoint.Api.IntegrationTests.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;
using Applications = BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications.JudgeApplicationsApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Entries;

/// <summary>The form and the registration of beers (US57, FR-235 to FR-245).</summary>
public sealed class RegisterBeersApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task TheFormCarriesWhatIsNeededToFillItIn()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        using var brewer = ClientFor(factory, account);

        var form = await FormAsync(brewer, competition.Slug);

        Assert.Equal(
            [
                "beersLeft", "brewer", "categories", "competitionName", "consentVersion", "email", "limits", "paymentsPaused", "placesLeft",
                "pricePerBeerCents", "registrationState",
            ],
            Keys(form));
        Assert.Equal(competition.Name, form.GetProperty("competitionName").GetString());
        Assert.Equal("Open", form.GetProperty("registrationState").GetString());
        Assert.Equal(account.Email, form.GetProperty("email").GetString());
        Assert.Equal(10, form.GetProperty("beersLeft").GetInt32());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, form.GetProperty("placesLeft").ValueKind);
        Assert.False(string.IsNullOrWhiteSpace(form.GetProperty("consentVersion").GetString()));
        Assert.Null(Text(form.GetProperty("brewer"), "fullName"));
        Assert.Equal(
            [
                "abvMax", "abvMin", "acceMemberNumber", "beerName", "collaboratorEmail", "collaboratorsPerBeer",
                "entryInstructions", "fullName", "hops", "malts", "otherIngredients", "phone", "yeast",
            ],
            Keys(form.GetProperty("limits")));
        var hoppy = Assert.Single(
            form.GetProperty("categories").EnumerateArray(), c => c.GetProperty("id").GetGuid() == competition.HoppyCategory);
        Assert.Equal(["id", "name", "styles"], Keys(hoppy));
        var style = Assert.Single(hoppy.GetProperty("styles").EnumerateArray());
        Assert.Equal(["code", "name"], Keys(style));
        Assert.Equal("21A", style.GetProperty("code").GetString());
    }

    [Fact]
    public async Task TwoBeersBecomeEntriesAndOneEmailListsThemWithoutBlindCodes()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer, entryLimit: 20);
        var account = NewAccount();
        using var brewer = ClientFor(factory, account);
        var second = Beer(competition, "Noche Cerrada");
        second["categoryId"] = competition.DarkCategory;
        second["styleCode"] = "20C";
        second["collaboratorEmails"] = new[] { "amiga@brew.example", "amiga@brew.example", account.Email };

        using var response = await RegisterAsync(brewer, competition.Slug, [Beer(competition), second]);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.Equal(["entries", "payment"], Keys(body));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, body.GetProperty("payment").ValueKind);
        var entries = body.GetProperty("entries").EnumerateArray().ToList();
        Assert.Equal(2, entries.Count);
        Assert.All(entries, e =>
        {
            Assert.Equal(["beerName", "id", "status"], Keys(e));
            Assert.Equal("Registered", e.GetProperty("status").GetString());
        });

        var participant = Assert.Single(await ParticipantsAsync(factory, competition.Id));
        Assert.Equal((account.Sub, account.Email), (participant.KeycloakUserId, participant.Email));
        Assert.Equal("provisional-2", participant.ConsentVersion);
        Assert.NotNull(participant.ConsentAt);

        var stored = await EntriesAsync(factory, competition.Id);
        Assert.Equal(entries.Select(e => e.GetProperty("id").GetGuid()).Order(), stored.Select(e => e.Id).Order());
        Assert.Equal(2, stored.Select(e => e.BlindCode).Distinct(StringComparer.Ordinal).Count());
        var listed = await GetJsonAsync(organizer, $"/api/v1/competitions/{competition.Id}/entries");
        Assert.Equal(2, listed.GetArrayLength());

        await AssertEmailCountAsync(factory, account.Email, 1);
        var mail = Assert.Single(Emails(factory).Sent, s => s.ToEmail == account.Email);
        Assert.Contains("Lupulo Feroz", mail.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("Noche Cerrada", mail.HtmlBody, StringComparison.Ordinal);
        var form = await FormAsync(brewer, competition.Slug);
        Assert.All(stored, e =>
        {
            Assert.DoesNotContain(e.BlindCode, body.GetRawText(), StringComparison.Ordinal);
            Assert.DoesNotContain(e.BlindCode, form.GetRawText(), StringComparison.Ordinal);
            Assert.DoesNotContain(e.BlindCode, mail.Subject + mail.HtmlBody, StringComparison.Ordinal);
        });
        Assert.Equal(8, form.GetProperty("beersLeft").GetInt32());
        Assert.Equal(18, form.GetProperty("placesLeft").GetInt32());

        var darkId = stored.Single(e => e.BeerName == "Noche Cerrada").Id;
        await using var scope = factory.Services.CreateAsyncScope();
        var collaborators = await scope.ServiceProvider.GetTestDb().EntryCollaborators.AsNoTracking()
            .Where(c => c.BeerEntryId == darkId)
            .Select(c => c.Email)
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(["amiga@brew.example"], collaborators);
    }

    [Fact]
    public async Task EveryWrongFieldIsReportedAtItsPathAndNothingIsRegistered()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var tooLong = new string('x', 1001);
        var details = Brewer(string.Empty);
        details["acceMemberNumber"] = new string('1', 51);
        details["phone"] = new string('6', 31);
        var beer = Beer(competition, string.Empty);
        beer["styleCode"] = string.Empty;
        beer["abvPercent"] = 100;
        beer["malts"] = tooLong;
        beer["hops"] = tooLong;
        beer["yeast"] = tooLong;
        beer["otherIngredients"] = tooLong;
        beer["entryInstructions"] = tooLong;
        beer["collaboratorEmails"] = new[] { "amiga@brew.example", "no-es-un-correo" };

        var other = Beer(competition, "Otra");
        other["categoryId"] = Guid.Empty;
        other["abvPercent"] = 4.555m;
        other["brewDate"] = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);
        other["collaboratorEmails"] = Enumerable.Range(0, 6).Select(i => $"c{i}@brew.example").ToArray();
        var dates = Beer(competition, "Fechas");
        dates["brewDate"] = "2026-03-20";
        dates["bottlingDate"] = "2026-03-01";

        using var response = await PostAsync(brewer, competition.Slug, new
        {
            submissionId = Guid.Empty,
            brewer = details,
            beers = new[] { beer, other, dates },
            consent = new { accepted = true, version = "old" },
        });

        var fields = await AssertInvalidAsync(response);
        string[] expected =
        [
            "brewer.fullName", "brewer.acceMemberNumber", "brewer.phone", "beers[0].beerName", "beers[0].styleCode",
            "beers[0].abvPercent", "beers[0].malts", "beers[0].hops", "beers[0].yeast", "beers[0].otherIngredients",
            "beers[0].entryInstructions", "beers[0].collaboratorEmails[1]", "beers[1].categoryId", "beers[1].abvPercent",
            "beers[1].brewDate", "beers[1].collaboratorEmails", "beers[2].bottlingDate", "consent.version", "submissionId",
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal), fields.Order(StringComparer.Ordinal));

        using var noBeers = await PostAsync(brewer, competition.Slug, new
        {
            submissionId = Guid.NewGuid(),
            brewer = Brewer(),
            consent = new { accepted = true, version = "old" },
        });
        Assert.Contains("beers", await AssertInvalidAsync(noBeers));
        Assert.Empty(await EntriesAsync(factory, competition.Id));
        Assert.Empty(await ParticipantsAsync(factory, competition.Id));
    }

    [Fact]
    public async Task AStyleOutsideItsCategoryOrAnUnknownCategoryRefusesTheWholeForm()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var outside = Beer(competition, "Fuera de sitio");
        outside["styleCode"] = "20C";
        var unknown = Beer(competition, "Sin categoria");
        unknown["categoryId"] = Guid.NewGuid();

        using var wrongStyle = await RegisterAsync(brewer, competition.Slug, [Beer(competition), outside]);
        using var wrongCategory = await RegisterAsync(brewer, competition.Slug, [unknown]);

        Assert.Contains("beers[1].styleCode", await AssertInvalidAsync(wrongStyle));
        Assert.Contains("beers[0].categoryId", await AssertInvalidAsync(wrongCategory));
        Assert.Empty(await EntriesAsync(factory, competition.Id));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public async Task AFormTakesFromOneToTenBeers(int count)
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var beers = Enumerable.Range(0, count).Select(i => Beer(competition, $"Cerveza {i}")).ToArray();

        using var response = await RegisterAsync(brewer, competition.Slug, beers);

        Assert.Contains("beers", await AssertInvalidAsync(response));
        Assert.Empty(await EntriesAsync(factory, competition.Id));
    }

    [Fact]
    public async Task WithoutThePrivacyTextAcceptedTheFormIsRefused()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var version = (await FormAsync(brewer, competition.Slug)).GetProperty("consentVersion").GetString();

        using var response = await PostAsync(brewer, competition.Slug, new
        {
            submissionId = Guid.NewGuid(),
            brewer = Brewer(),
            beers = new[] { Beer(competition) },
            consent = new { accepted = false, version },
        });

        Assert.Contains("consent.accepted", await AssertInvalidAsync(response));
        Assert.Empty(await EntriesAsync(factory, competition.Id));
    }

    [Theory]
    [InlineData(5, 30, "Upcoming")]
    [InlineData(-30, -5, "Closed")]
    public async Task OutsideTheRegistrationWindowNothingIsRegistered(int opensIn, int closesIn, string state)
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer, opensIn, closesIn);
        using var brewer = ClientFor(factory, NewAccount());
        Assert.Equal(state, (await FormAsync(brewer, competition.Slug)).GetProperty("registrationState").GetString());

        using var response = await RegisterAsync(brewer, competition.Slug, [Beer(competition)]);

        var problem = await AssertProblemAsync(response, HttpStatusCode.Conflict, "registration-closed");
        Assert.Equal(state, problem.GetProperty("registrationState").GetString());
        Assert.Empty(await EntriesAsync(factory, competition.Id));
    }

    [Fact]
    public async Task MoreBeersThanFreePlacesRegistersNoneAndSaysHowManyAreLeft()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer, entryLimit: 1);
        using var brewer = ClientFor(factory, NewAccount());

        using var response = await RegisterAsync(brewer, competition.Slug, [Beer(competition), Beer(competition, "Otra")]);

        var problem = await AssertProblemAsync(response, HttpStatusCode.Conflict, "entry-limit-reached");
        Assert.Equal("competition", problem.GetProperty("scope").GetString());
        Assert.Equal(1, problem.GetProperty("available").GetInt32());
        Assert.Empty(await EntriesAsync(factory, competition.Id));
    }

    [Fact]
    public async Task ABrewerMayHaveTenBeersInACompetitionAndNoMore()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var eight = Enumerable.Range(0, 8).Select(i => Beer(competition, $"Cerveza {i}")).ToArray();
        await RegisterOkAsync(brewer, competition.Slug, eight);

        using var response = await RegisterAsync(
            brewer, competition.Slug, [Beer(competition, "Nueve"), Beer(competition, "Diez"), Beer(competition, "Once")]);

        var problem = await AssertProblemAsync(response, HttpStatusCode.Conflict, "entry-limit-reached");
        Assert.Equal("brewer", problem.GetProperty("scope").GetString());
        Assert.Equal(2, problem.GetProperty("available").GetInt32());
        Assert.Equal(8, (await EntriesAsync(factory, competition.Id)).Count);
    }

    [Fact]
    public async Task SendingTheSameFormAgainRegistersTheBeersOnce()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer, entryLimit: 1);
        var account = NewAccount();
        using var brewer = ClientFor(factory, account);
        var body = await FormBodyAsync(brewer, competition.Slug, [Beer(competition)]);

        using var first = await PostAsync(brewer, competition.Slug, body);
        using var again = await PostAsync(brewer, competition.Slug, body);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal((await JsonAsync(first)).GetRawText(), (await JsonAsync(again)).GetRawText());
        Assert.Single(await EntriesAsync(factory, competition.Id));
        await AssertEmailCountAsync(factory, account.Email, 1);
    }

    [Fact]
    public async Task ARepeatedFormAnswersWithItsBeersInTheOrderTheyWereTyped()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        // Ten, so that ids created in the same millisecond cannot come out in order by chance.
        string[] typed = [.. Enumerable.Range(1, 10).Select(i => $"Cerveza {i}")];
        var body = await FormBodyAsync(brewer, competition.Slug, [.. typed.Select(name => Beer(competition, name))]);

        using var first = await PostAsync(brewer, competition.Slug, body);
        using var again = await PostAsync(brewer, competition.Slug, body);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(
            typed, (await JsonAsync(again)).GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("beerName").GetString()));
    }

    [Fact]
    public async Task OnlyBrewersRegisterAndAnUnknownCompetitionIsNotFound()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var anonymous = factory.CreateClient();
        using var judge = ClientFor(factory, NewAccount("judge"), "JUDGE");
        using var brewer = ClientFor(factory, NewAccount());

        using var anonymousForm = await GetFormAsync(anonymous, competition.Slug);
        using var judgeForm = await GetFormAsync(judge, competition.Slug);
        using var judgePost = await PostAsync(judge, competition.Slug, new { });
        using var organizerForm = await GetFormAsync(organizer, competition.Slug);
        using var unknown = await GetFormAsync(brewer, "no-existe");
        using var unknownPost = await RegisterUnknownAsync(brewer, competition);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymousForm.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, judgeForm.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, judgePost.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, organizerForm.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownPost.StatusCode);
    }

    private static async Task<HttpResponseMessage> RegisterUnknownAsync(HttpClient brewer, EntriesApi.Competition competition) =>
        await PostAsync(brewer, "no-existe", await FormBodyAsync(brewer, competition.Slug, [Beer(competition)]));

    // FR-243: an id that another account used registers nothing of theirs and reveals nothing.
    [Fact]
    public async Task ASubmissionIdNeverReachesAnotherAccountsBeers()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer, entryLimit: 1);
        using var first = ClientFor(factory, NewAccount());
        using var other = ClientFor(factory, NewAccount());
        var submissionId = Guid.NewGuid();
        using var registered = await RegisterAsync(first, competition.Slug, [Beer(competition)], submissionId: submissionId);
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);

        using var response = await RegisterAsync(other, competition.Slug, [Beer(competition)], submissionId: submissionId);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "entry-limit-reached");
    }

    [Fact]
    public async Task SimultaneousSendsOfOneFormRegisterItOnce()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var body = await FormBodyAsync(brewer, competition.Slug, [Beer(competition)]);

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => PostAsync(brewer, competition.Slug, body)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(4, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Single(await EntriesAsync(factory, competition.Id));
    }

    // FR-226, FR-248: the beers of an accepted judge are marked as they are registered, and the account identifies the
    // judge even when the brewer's address is another one.
    [Fact]
    public async Task ABeerOfAnAcceptedJudgeIsNotValidForBestOfShowAndTheyCannotBeSeatedWithIt()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var judging = Applications.NewAccount();
        var helping = Applications.NewAccount();
        foreach (var applicant in new[] { judging, helping })
        {
            using var judge = Applications.ClientFor(factory, applicant);
            var application = await Applications.ApplyOkAsync(judge, competition.Slug);
            await Applications.DecideOkAsync(organizer, competition.Id, application, "Accepted");
        }

        var brewing = new Account(judging.Sub, $"other-{judging.Email}");
        using var brewer = ClientFor(factory, brewing);
        using var stranger = ClientFor(factory, NewAccount());
        var helped = Beer(competition, "Con ayuda");
        helped["collaboratorEmails"] = new[] { helping.Email };

        await RegisterOkAsync(brewer, competition.Slug, [Beer(competition, "Propia")]);
        await RegisterOkAsync(stranger, competition.Slug, [helped, Beer(competition, "Ajena")]);

        var entries = await EntriesAsync(factory, competition.Id);
        var own = entries.Single(e => e.BeerName == "Propia").Id;
        Assert.True(await Applications.NotValidForBosAsync(factory, own));
        Assert.True(await Applications.NotValidForBosAsync(factory, entries.Single(e => e.BeerName == "Con ayuda").Id));
        Assert.False(await Applications.NotValidForBosAsync(factory, entries.Single(e => e.BeerName == "Ajena").Id));

        var judgeId = await Applications.JudgeIdAsync(organizer, competition.Id, judging.Email);
        using var seating = await organizer.PostAsJsonAsync(
            $"/api/v1/competitions/{competition.Id}/tables",
            new { name = "Mesa 1", judgeIds = new[] { judgeId }, beerEntryIds = new[] { own } },
            TestContext.Current.CancellationToken);
        await AssertProblemAsync(seating, HttpStatusCode.Conflict, "conflict-of-interest");
    }

    [Fact]
    public async Task TheConfirmationEncodesWhatTheBrewerTyped()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        using var brewer = ClientFor(factory, account);

        await RegisterOkAsync(brewer, competition.Slug, [Beer(competition, "Lager <b>de</b> Ana")]);

        await AssertEmailCountAsync(factory, account.Email, 1);
        var mail = Assert.Single(Emails(factory).Sent, s => s.ToEmail == account.Email);
        Assert.Contains("Lager &lt;b&gt;de&lt;/b&gt; Ana", mail.HtmlBody, StringComparison.Ordinal);
    }
}
