using System.Net;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications.JudgeApplicationsApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications;

/// <summary>The form, sending, "my applications" and withdrawing (US54, FR-215 to FR-219, FR-227).</summary>
public sealed class ApplyAsJudgeApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly object Profile = new
    {
        bjcpRank = "Certificado",
        bjcpId = "E1234",
        preferredCategory = "IPA",
        preferences = "Mesa de mañana",
    };

    [Fact]
    public async Task ApplyingCreatesAPendingApplicationWithTheNameAndEmailOfTheAccount()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        using var judge = ClientFor(factory, account);

        var form = await FormAsync(judge, competition.Slug);
        Assert.Equal(competition.Name, form.GetProperty("competitionName").GetString());
        Assert.Equal("Open", form.GetProperty("registrationState").GetString());
        Assert.True(form.GetProperty("canApply").GetBoolean());
        Assert.False(Has(form, "application"));
        Assert.Null(Text(form.GetProperty("profile"), "bjcpRank"));

        using var response = await ApplyAsync(judge, competition.Slug, Profile);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await JsonAsync(response);
        Assert.Equal(["id", "status"], Keys(created));
        Assert.Equal("Pending", created.GetProperty("status").GetString());

        var after = await FormAsync(judge, competition.Slug);
        Assert.False(after.GetProperty("canApply").GetBoolean());
        Assert.Equal("Pending", after.GetProperty("application").GetProperty("status").GetString());
        Assert.False(after.GetProperty("application").GetProperty("selectionClosed").GetBoolean());

        var listed = Assert.Single(await ApplicationsAsync(organizer, competition.Id));
        Assert.Equal(
            ["allergies", "bjcpId", "bjcpRank", "decidedAt", "displayName", "email", "id", "preferences", "preferredCategory", "status", "submittedAt"],
            Keys(listed));
        Assert.Equal(account.Name, listed.GetProperty("displayName").GetString());
        Assert.Equal(account.Email, listed.GetProperty("email").GetString());
        Assert.Equal("Certificado", listed.GetProperty("bjcpRank").GetString());
        Assert.Equal("E1234", listed.GetProperty("bjcpId").GetString());

        var mine = Assert.Single(await MineAsync(judge));
        Assert.Equal(created.GetProperty("id").GetGuid(), mine.GetProperty("id").GetGuid());
        Assert.Equal(competition.Name, mine.GetProperty("competitionName").GetString());
        Assert.Equal(competition.Slug, mine.GetProperty("competitionSlug").GetString());
        Assert.Equal("Pending", mine.GetProperty("status").GetString());
        Assert.False(mine.GetProperty("selectionClosed").GetBoolean());
    }

    [Fact]
    public async Task ASecondFormShowsTheLastDataAndChangingItLeavesTheEarlierApplication()
    {
        using var organizer = OrganizerClient(factory);
        var first = await PublishAsync(organizer);
        var second = await PublishAsync(organizer);
        using var judge = ClientFor(factory, NewAccount());
        await ApplyOkAsync(judge, first.Slug, Profile);

        var form = (await FormAsync(judge, second.Slug)).GetProperty("profile");
        Assert.Equal("Certificado", Text(form, "bjcpRank"));
        Assert.Equal("E1234", Text(form, "bjcpId"));
        Assert.Equal("IPA", Text(form, "preferredCategory"));
        Assert.Equal("Mesa de mañana", Text(form, "preferences"));

        await ApplyOkAsync(judge, second.Slug, new { bjcpRank = "Nacional" });

        var earlier = Assert.Single(await ApplicationsAsync(organizer, first.Id));
        Assert.Equal("Certificado", Text(earlier, "bjcpRank"));
        Assert.Equal("E1234", Text(earlier, "bjcpId"));
        Assert.Equal(2, (await MineAsync(judge)).Count);
    }

    [Fact]
    public async Task ASecondApplicationToTheSameCompetitionConflicts()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var judge = ClientFor(factory, NewAccount());
        await ApplyOkAsync(judge, competition.Slug);

        using var again = await ApplyAsync(judge, competition.Slug);

        await AssertProblemAsync(again, HttpStatusCode.Conflict, "already-applied");
        Assert.Single(await ApplicationsAsync(organizer, competition.Id));
    }

    [Theory]
    [InlineData(5, 30, "Upcoming")]
    [InlineData(-30, -5, "Closed")]
    public async Task OutsideTheRegistrationWindowNobodyCanApply(int opensIn, int closesIn, string state)
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer, opensIn, closesIn);
        using var judge = ClientFor(factory, NewAccount());

        var form = await FormAsync(judge, competition.Slug);
        Assert.Equal(state, form.GetProperty("registrationState").GetString());
        Assert.False(form.GetProperty("canApply").GetBoolean());

        using var response = await ApplyAsync(judge, competition.Slug);

        var problem = await AssertProblemAsync(response, HttpStatusCode.Conflict, "registration-closed");
        Assert.Equal(state, problem.GetProperty("registrationState").GetString());
        Assert.Empty(await ApplicationsAsync(organizer, competition.Id));
    }

    [Fact]
    public async Task AFullCompetitionStillTakesJudges()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer, entryLimit: 1);
        await SeedEntryAsync(factory, competition.Id, "brewer@brew.example");
        using var judge = ClientFor(factory, NewAccount());

        Assert.Equal("Full", (await FormAsync(judge, competition.Slug)).GetProperty("registrationState").GetString());
        await ApplyOkAsync(judge, competition.Slug);
    }

    [Fact]
    public async Task AWithdrawnApplicationCannotBeAcceptedAndCanBeSentAgainWhileOpen()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var judge = ClientFor(factory, NewAccount());
        var id = await ApplyOkAsync(judge, competition.Slug, Profile);

        using (var withdrawn = await WithdrawAsync(judge, id))
        {
            Assert.Equal(HttpStatusCode.NoContent, withdrawn.StatusCode);
        }

        using (var twice = await WithdrawAsync(judge, id))
        {
            await AssertProblemAsync(twice, HttpStatusCode.Conflict, "invalid-state-transition");
        }

        using (var accept = await DecideAsync(organizer, competition.Id, id, "Accepted"))
        {
            await AssertProblemAsync(accept, HttpStatusCode.Conflict, "invalid-state-transition");
        }

        Assert.True((await FormAsync(judge, competition.Slug)).GetProperty("canApply").GetBoolean());
        await ApplyOkAsync(judge, competition.Slug, new { bjcpRank = "Nacional" });

        var listed = Assert.Single(await ApplicationsAsync(organizer, competition.Id));
        Assert.Equal("Pending", listed.GetProperty("status").GetString());
        Assert.Equal("Nacional", Text(listed, "bjcpRank"));

        using var closed = await ApplyAsync(judge, (await PublishAsync(organizer, -30, -5)).Slug);
        await AssertProblemAsync(closed, HttpStatusCode.Conflict, "registration-closed");
    }

    [Fact]
    public async Task AWithdrawnApplicationCannotBeSentAgainOnceRegistrationCloses()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var judge = ClientFor(factory, NewAccount());
        var id = await ApplyOkAsync(judge, competition.Slug);
        using (var withdrawn = await WithdrawAsync(judge, id))
        {
            Assert.Equal(HttpStatusCode.NoContent, withdrawn.StatusCode);
        }

        await MessagingDb.ExecuteAsync(
            factory.ConnectionString,
            "UPDATE organization.\"Competitions\" SET \"EndRegistration\" = CURRENT_DATE - 5 WHERE \"Id\" = @id",
            ("id", competition.Id));

        using var again = await ApplyAsync(judge, competition.Slug);

        await AssertProblemAsync(again, HttpStatusCode.Conflict, "registration-closed");
    }

    [Theory]
    [InlineData("Accepted")]
    [InlineData("Rejected")]
    public async Task ADecidedApplicationCannotBeWithdrawnNorSentAgain(string decision)
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var judge = ClientFor(factory, NewAccount());
        var id = await ApplyOkAsync(judge, competition.Slug);
        await DecideOkAsync(organizer, competition.Id, id, decision);

        using var withdraw = await WithdrawAsync(judge, id);
        await AssertProblemAsync(withdraw, HttpStatusCode.Conflict, "invalid-state-transition");
        using var again = await ApplyAsync(judge, competition.Slug);
        await AssertProblemAsync(again, HttpStatusCode.Conflict, "already-applied");

        var mine = Assert.Single(await MineAsync(judge));
        Assert.Equal(decision, mine.GetProperty("status").GetString());
        Assert.True(Has(mine, "decidedAt"));
        Assert.False((await FormAsync(judge, competition.Slug)).GetProperty("canApply").GetBoolean());
    }

    [Fact]
    public async Task AnotherPersonsApplicationIsNotFoundAndNotListed()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var owner = ClientFor(factory, NewAccount());
        using var other = ClientFor(factory, NewAccount("other"));
        var id = await ApplyOkAsync(owner, competition.Slug, Profile);

        using var withdraw = await WithdrawAsync(other, id);

        Assert.Equal(HttpStatusCode.NotFound, withdraw.StatusCode);
        Assert.Empty(await MineAsync(other));
        var form = await FormAsync(other, competition.Slug);
        Assert.False(Has(form, "application"));
        Assert.Null(Text(form.GetProperty("profile"), "bjcpId"));
        Assert.Equal("Pending", Assert.Single(await MineAsync(owner)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task AnUnknownSlugIsNotFound()
    {
        using var judge = ClientFor(factory, NewAccount());

        using var form = await GetFormAsync(judge, "no-existe");
        using var apply = await ApplyAsync(judge, "no-existe");

        Assert.Equal(HttpStatusCode.NotFound, form.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, apply.StatusCode);
    }

    [Fact]
    public async Task OnlyJudgesApplyAndOnlyOrganizersReview()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var anonymous = factory.CreateClient();
        using var brewer = ClientFor(factory, NewAccount("brewer"), "BREWER");
        using var judge = ClientFor(factory, NewAccount());
        var id = await ApplyOkAsync(judge, competition.Slug);

        using var anonymousForm = await GetFormAsync(anonymous, competition.Slug);
        using var brewerForm = await GetFormAsync(brewer, competition.Slug);
        using var brewerApply = await ApplyAsync(brewer, competition.Slug);
        using var brewerMine = await ListMineAsync(brewer);
        using var judgeList = await ListAsync(judge, competition.Id);
        using var judgeDecides = await DecideAsync(judge, competition.Id, id, "Accepted");

        Assert.Equal(HttpStatusCode.Unauthorized, anonymousForm.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, brewerForm.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, brewerApply.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, brewerMine.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, judgeList.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, judgeDecides.StatusCode);
    }
}
