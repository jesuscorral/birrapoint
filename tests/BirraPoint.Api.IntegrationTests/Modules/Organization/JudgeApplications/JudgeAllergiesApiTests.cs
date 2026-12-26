using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications.JudgeApplicationsApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications;

/// <summary>Declaring and correcting allergies and what the organizer reads (US60, US61, FR-251 to FR-258).</summary>
public sealed class JudgeAllergiesApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Other = "Kiwi y mango";

    private static readonly string[] Gluten = ["Gluten"];
    private static readonly string[] Fish = ["Fish"];

    [Fact]
    public async Task DeclaringNeedsAConsentToTheCurrentTextAndAValidAnswer()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var judge = ClientFor(factory, NewAccount());
        var version = await VersionAsync(judge, competition.Slug);
        var consent = new { accepted = true, version };

        (object Allergies, string Key)[] refused =
        [
            (new { allergens = Gluten }, "allergies.consent.accepted"),
            (new { allergens = Gluten, consent = new { accepted = false, version } }, "allergies.consent.accepted"),
            (new { allergens = Array.Empty<string>(), other = Other }, "allergies.consent.accepted"),
            (new { allergens = Gluten, consent = new { accepted = true, version = "outdated" } }, "allergies.consent.version"),
            (new { allergens = new[] { "Kryptonite" }, consent }, "allergies.allergens"),
            (new { allergens = new[] { "Gluten", "Gluten" }, consent }, "allergies.allergens"),
            (new { allergens = Gluten, other = new string('a', 201), consent }, "allergies.other"),
        ];
        foreach (var (allergies, key) in refused)
        {
            using var response = await ApplyAsync(judge, competition.Slug, new { allergies });
            var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation");
            Assert.True(problem.GetProperty("errors").TryGetProperty(key, out _), $"{key} expected in {problem}");
        }

        Assert.Empty(await ApplicationsAsync(organizer, competition.Id));
        Assert.False(Has((await FormAsync(judge, competition.Slug)).GetProperty("profile"), "allergies"));
    }

    [Fact]
    public async Task DeclaringNothingNeedsNoConsentAndStoresNothing()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        using var judge = ClientFor(factory, account);

        await ApplyOkAsync(judge, competition.Slug, new { allergies = new { allergens = Array.Empty<string>(), other = "" } });

        Assert.False(Has(Assert.Single(await ApplicationsAsync(organizer, competition.Id)), "allergies"));
        Assert.False(Has(Assert.Single(await MineAsync(judge)), "allergies"));
        Assert.Equal(0, await RowsWithDeclarationAsync("JudgeApplications", competition.Id));
    }

    [Fact]
    public async Task ADeclarationIsStoredWithItsConsentShownToTheOrganizerAndPrefillsTheNextForm()
    {
        using var organizer = OrganizerClient(factory);
        var first = await PublishAsync(organizer);
        var second = await PublishAsync(organizer);
        var account = NewAccount();
        using var judge = ClientFor(factory, account);

        var id = await ApplyOkAsync(judge, first.Slug, await BodyAsync(judge, first.Slug, ["Gluten", "Milk"], Other));
        await DecideOkAsync(organizer, first.Id, id, "Accepted");

        AssertDeclaration(Assert.Single(await ApplicationsAsync(organizer, first.Id)), ["Gluten", "Milk"], Other);
        AssertDeclaration(Assert.Single(await JudgesAsync(organizer, first.Id)), ["Gluten", "Milk"], Other);
        var mine = Assert.Single(await MineAsync(judge));
        AssertDeclaration(mine, ["Gluten", "Milk"], Other);
        Assert.True(mine.GetProperty("allergiesEditable").GetBoolean());
        // The answer comes back filled in; the consent does not travel with it.
        var form = await FormAsync(judge, second.Slug);
        AssertDeclaration(form.GetProperty("profile"), ["Gluten", "Milk"], Other);

        var version = form.GetProperty("allergiesConsentVersion").GetString();
        foreach (var table in new[] { "JudgeApplications", "Judges" })
        {
            Assert.Equal(1, await MessagingDb.CountAsync(
                factory.ConnectionString,
                $"SELECT count(*) FROM organization.\"{table}\" WHERE \"CompetitionId\" = @id AND \"AllergiesConsentVersion\" = @version " +
                "AND \"AllergiesConsentAt\" > now() - interval '5 minutes'",
                ("id", first.Id), ("version", version!)));
        }
    }

    [Fact]
    public async Task CorrectingAPendingAndAnAcceptedApplicationReachesItsJudgeAndTheAccountButNoOtherCompetition()
    {
        using var organizer = OrganizerClient(factory);
        var first = await PublishAsync(organizer);
        var second = await PublishAsync(organizer);
        var third = await PublishAsync(organizer);
        var account = NewAccount();
        using var judge = ClientFor(factory, account);
        var id = await ApplyOkAsync(judge, first.Slug, await BodyAsync(judge, first.Slug, ["Gluten"]));
        await ApplyOkAsync(judge, second.Slug, await BodyAsync(judge, second.Slug, ["Fish"]));

        await CorrectAsync(judge, first.Slug, id, ["Eggs"], Other);

        var pending = Assert.Single(await ApplicationsAsync(organizer, first.Id));
        AssertDeclaration(pending, ["Eggs"], Other);
        Assert.Equal("Pending", pending.GetProperty("status").GetString());

        await DecideOkAsync(organizer, first.Id, id, "Accepted");
        await CorrectAsync(judge, first.Slug, id, ["Nuts", "Sesame"]);

        AssertDeclaration(Assert.Single(await ApplicationsAsync(organizer, first.Id)), ["Nuts", "Sesame"], null);
        AssertDeclaration(Assert.Single(await JudgesAsync(organizer, first.Id)), ["Nuts", "Sesame"], null);
        AssertDeclaration((await FormAsync(judge, third.Slug)).GetProperty("profile"), ["Nuts", "Sesame"], null);
        AssertDeclaration(Assert.Single(await ApplicationsAsync(organizer, second.Id)), ["Fish"], null);
        Assert.Equal("Accepted", Assert.Single(await ApplicationsAsync(organizer, first.Id)).GetProperty("status").GetString());

        using (var cleared = await PutAsync(judge, id, new { allergies = (object?)null }))
        {
            Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        }

        Assert.False(Has(Assert.Single(await ApplicationsAsync(organizer, first.Id)), "allergies"));
        Assert.False(Has(Assert.Single(await JudgesAsync(organizer, first.Id)), "allergies"));
        Assert.False(Has((await FormAsync(judge, third.Slug)).GetProperty("profile"), "allergies"));
        // The consent record goes away with the answer.
        Assert.Equal(0, await RowsWithDeclarationAsync("JudgeApplications", first.Id));
        Assert.Equal(0, await RowsWithDeclarationAsync("Judges", first.Id));
    }

    [Fact]
    public async Task ADeclarationClearedWhilePendingDoesNotComeBackOnAcceptance()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var judge = ClientFor(factory, NewAccount());
        var id = await ApplyOkAsync(judge, competition.Slug, await BodyAsync(judge, competition.Slug, ["Gluten"]));

        using (var cleared = await PutAsync(judge, id, new { allergies = new { allergens = Array.Empty<string>() } }))
        {
            Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        }

        await DecideOkAsync(organizer, competition.Id, id, "Accepted");

        Assert.False(Has(Assert.Single(await JudgesAsync(organizer, competition.Id)), "allergies"));
    }

    [Fact]
    public async Task ACorrectionIsValidatedAsAnApplicationIs()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var judge = ClientFor(factory, NewAccount());
        var id = await ApplyOkAsync(judge, competition.Slug, await BodyAsync(judge, competition.Slug, ["Gluten"]));

        using var response = await PutAsync(judge, id, new { allergies = new { allergens = Fish } });

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation");
        Assert.True(problem.GetProperty("errors").TryGetProperty("allergies.consent.accepted", out _));
        AssertDeclaration(Assert.Single(await ApplicationsAsync(organizer, competition.Id)), ["Gluten"], null);
    }

    [Fact]
    public async Task OnceTheEvaluationStartsTheAnswerIsShownButCannotChange()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var judge = ClientFor(factory, NewAccount());
        var id = await ApplyOkAsync(judge, competition.Slug, await BodyAsync(judge, competition.Slug, ["Gluten"]));
        await DecideOkAsync(organizer, competition.Id, id, "Accepted");
        var body = await BodyAsync(judge, competition.Slug, ["Fish"]);
        await TransitionAsync(organizer, competition.Id, "InEvaluation");

        using var response = await PutAsync(judge, id, body);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "selection-frozen");
        var mine = Assert.Single(await MineAsync(judge));
        AssertDeclaration(mine, ["Gluten"], null);
        Assert.False(mine.GetProperty("allergiesEditable").GetBoolean());
        AssertDeclaration(Assert.Single(await JudgesAsync(organizer, competition.Id)), ["Gluten"], null);
    }

    [Fact]
    public async Task TheOrganizerGetsNoDeclarationOfAWithdrawnOrRejectedApplication()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var leaving = NewAccount();
        var refused = NewAccount();
        using var leavingJudge = ClientFor(factory, leaving);
        using var refusedJudge = ClientFor(factory, refused);
        var leavingId = await ApplyOkAsync(
            leavingJudge, competition.Slug, await BodyAsync(leavingJudge, competition.Slug, ["Gluten"]));
        var refusedId = await ApplyOkAsync(
            refusedJudge, competition.Slug, await BodyAsync(refusedJudge, competition.Slug, ["Fish"]));

        using (var withdrawn = await WithdrawAsync(leavingJudge, leavingId))
        {
            Assert.Equal(HttpStatusCode.NoContent, withdrawn.StatusCode);
        }

        await DecideOkAsync(organizer, competition.Id, refusedId, "Rejected");

        Assert.All(await ApplicationsAsync(organizer, competition.Id), listed => Assert.False(Has(listed, "allergies")));
        // Nothing is erased: the judge still reads it and the organizer does again once it counts.
        AssertDeclaration(Assert.Single(await MineAsync(leavingJudge)), ["Gluten"], null);
        await DecideOkAsync(organizer, competition.Id, refusedId, "Accepted");
        var accepted = Assert.Single(
            await ApplicationsAsync(organizer, competition.Id), a => a.GetProperty("id").GetGuid() == refusedId);
        AssertDeclaration(accepted, ["Fish"], null);
    }

    [Theory]
    [InlineData("Rejected")]
    [InlineData("Withdrawn")]
    public async Task ARejectedOrWithdrawnApplicationCannotBeCorrected(string status)
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var judge = ClientFor(factory, NewAccount());
        var id = await ApplyOkAsync(judge, competition.Slug, await BodyAsync(judge, competition.Slug, ["Gluten"]));
        var body = await BodyAsync(judge, competition.Slug, ["Fish"]);
        if (status == "Rejected")
        {
            await DecideOkAsync(organizer, competition.Id, id, status);
        }
        else
        {
            using var withdrawn = await WithdrawAsync(judge, id);
            Assert.Equal(HttpStatusCode.NoContent, withdrawn.StatusCode);
        }

        using var response = await PutAsync(judge, id, body);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "invalid-state-transition");
        Assert.False(Assert.Single(await MineAsync(judge)).GetProperty("allergiesEditable").GetBoolean());
        AssertDeclaration(Assert.Single(await MineAsync(judge)), ["Gluten"], null);
        Assert.False(Has(Assert.Single(await ApplicationsAsync(organizer, competition.Id)), "allergies"));

        if (status == "Withdrawn")
        {
            // Sent again, it takes the new answer.
            await ApplyOkAsync(judge, competition.Slug, await BodyAsync(judge, competition.Slug, ["Lupin"]));
            AssertDeclaration(Assert.Single(await ApplicationsAsync(organizer, competition.Id)), ["Lupin"], null);
        }
    }

    [Fact]
    public async Task OnlyTheJudgeThemselvesCorrectsAnApplication()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        using var owner = ClientFor(factory, account);
        using var other = ClientFor(factory, NewAccount("other"));
        using var brewer = ClientFor(factory, account, "BREWER");
        using var anonymous = factory.CreateClient();
        var id = await ApplyOkAsync(owner, competition.Slug, await BodyAsync(owner, competition.Slug, ["Gluten"]));
        var clear = new { allergies = (object?)null };

        using var asOther = await PutAsync(other, id, clear);
        using var unknown = await PutAsync(owner, Guid.NewGuid(), clear);
        using var asBrewer = await PutAsync(brewer, id, clear);
        using var asOrganizer = await PutAsync(organizer, id, clear);
        using var asAnonymous = await PutAsync(anonymous, id, clear);

        Assert.Equal(HttpStatusCode.NotFound, asOther.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, asBrewer.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, asOrganizer.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, asAnonymous.StatusCode);
        AssertDeclaration(Assert.Single(await ApplicationsAsync(organizer, competition.Id)), ["Gluten"], null);
    }

    private static async Task<string> VersionAsync(HttpClient judge, string slug) =>
        (await FormAsync(judge, slug)).GetProperty("allergiesConsentVersion").GetString()!;

    private static async Task<object> BodyAsync(HttpClient judge, string slug, string[] allergens, string? other = null) =>
        new { allergies = new { allergens, other, consent = new { accepted = true, version = await VersionAsync(judge, slug) } } };

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, Guid applicationId, object body) =>
        client.PutAsJsonAsync(
            $"/api/v1/me/judge-applications/{applicationId}/allergies", body, TestContext.Current.CancellationToken);

    private static async Task CorrectAsync(HttpClient judge, string slug, Guid id, string[] allergens, string? other = null)
    {
        using var response = await PutAsync(judge, id, await BodyAsync(judge, slug, allergens, other));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static void AssertDeclaration(JsonElement owner, string[] allergens, string? other)
    {
        var declaration = owner.GetProperty("allergies");
        Assert.Equal(["allergens", "other"], Keys(declaration));
        Assert.Equal(
            allergens.Order(StringComparer.Ordinal),
            declaration.GetProperty("allergens").EnumerateArray().Select(a => a.GetString()!).Order(StringComparer.Ordinal));
        Assert.Equal(other, Text(declaration, "other"));
    }

    private Task<long> RowsWithDeclarationAsync(string table, Guid competitionId) =>
        MessagingDb.CountAsync(
            factory.ConnectionString,
            $"SELECT count(*) FROM organization.\"{table}\" WHERE \"CompetitionId\" = @id AND (\"Allergens\" IS NOT NULL " +
            "OR \"OtherAllergies\" IS NOT NULL OR \"AllergiesConsentAt\" IS NOT NULL OR \"AllergiesConsentVersion\" IS NOT NULL)",
            ("id", competitionId));
}
