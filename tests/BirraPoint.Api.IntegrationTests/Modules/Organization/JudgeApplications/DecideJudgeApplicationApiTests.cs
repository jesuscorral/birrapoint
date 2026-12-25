using System.Net;
using System.Net.Http.Json;
using BirraPoint.Api.IntegrationTests.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications.JudgeApplicationsApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications;

/// <summary>The organizer's review and what it means for the judge (US55, FR-220 to FR-225).</summary>
public sealed class DecideJudgeApplicationApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task OnlyAcceptedApplicantsAreJudgesOfTheCompetition()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var (accepted, rejected, pending) = (NewAccount(), NewAccount(), NewAccount());
        var acceptedId = await ApplyAsAsync(accepted, competition);
        var rejectedId = await ApplyAsAsync(rejected, competition);
        await ApplyAsAsync(pending, competition);
        Assert.Empty(await JudgesAsync(organizer, competition.Id));

        await DecideOkAsync(organizer, competition.Id, acceptedId, "Accepted");
        await DecideOkAsync(organizer, competition.Id, rejectedId, "Rejected");

        var judge = Assert.Single(await JudgesAsync(organizer, competition.Id));
        Assert.Equal(accepted.Email, judge.GetProperty("email").GetString());
        Assert.False(Has(judge, "invitationStatus"));
        var statuses = (await ApplicationsAsync(organizer, competition.Id))
            .ToDictionary(a => a.GetProperty("email").GetString()!, a => a.GetProperty("status").GetString());
        Assert.Equal("Accepted", statuses[accepted.Email]);
        Assert.Equal("Rejected", statuses[rejected.Email]);
        Assert.Equal("Pending", statuses[pending.Email]);
    }

    [Fact]
    public async Task EachDecisionSendsOneEmailAndIsAudited()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        var id = await ApplyAsAsync(account, competition);

        await DecideOkAsync(organizer, competition.Id, id, "Accepted");
        await AssertEmailCountAsync(factory, account.Email, 1);
        var mail = Assert.Single(Emails(factory).Sent, s => s.ToEmail == account.Email);
        Assert.Contains(competition.Name, mail.Subject + mail.HtmlBody, StringComparison.Ordinal);

        await DecideOkAsync(organizer, competition.Id, id, "Accepted");
        await AssertEmailCountAsync(factory, account.Email, 1);

        await DecideOkAsync(organizer, competition.Id, id, "Rejected");
        await AssertEmailCountAsync(factory, account.Email, 2);
        Assert.Empty(await JudgesAsync(organizer, competition.Id));

        await DecideOkAsync(organizer, competition.Id, id, "Accepted");
        await AssertEmailCountAsync(factory, account.Email, 3);
        Assert.Single(await JudgesAsync(organizer, competition.Id));

        await using var scope = factory.Services.CreateAsyncScope();
        var entityId = id.ToString();
        var audited = await scope.ServiceProvider.GetTestDb().AuditLogs
            .CountAsync(a => a.EntityId == entityId, TestContext.Current.CancellationToken);
        Assert.Equal(3, audited);
    }

    [Fact]
    public async Task ASeatedJudgeCannotBeRejectedAndTheTableIsNamed()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        var id = await ApplyAsAsync(account, competition);
        await DecideOkAsync(organizer, competition.Id, id, "Accepted");
        var judgeId = await JudgeIdAsync(organizer, competition.Id, account.Email);
        using var created = await CreateTableAsync(organizer, competition.Id, "Mesa Azul", judgeId);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var tableId = (await JsonAsync(created)).GetProperty("id").GetGuid();

        using (var refused = await DecideAsync(organizer, competition.Id, id, "Rejected"))
        {
            var problem = await AssertProblemAsync(refused, HttpStatusCode.Conflict, "judge-seated");
            var table = Assert.Single(problem.GetProperty("tables").EnumerateArray());
            Assert.Equal(tableId, table.GetProperty("id").GetGuid());
            Assert.Equal("Mesa Azul", table.GetProperty("name").GetString());
        }

        Assert.Equal("Accepted", Assert.Single(await ApplicationsAsync(organizer, competition.Id)).GetProperty("status").GetString());

        using var unseated = await organizer.PutAsJsonAsync(
            $"/api/v1/competitions/{competition.Id}/tables/{tableId}",
            new { name = "Mesa Azul", judgeIds = Array.Empty<Guid>(), beerEntryIds = Array.Empty<Guid>() },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, unseated.StatusCode);
        await DecideOkAsync(organizer, competition.Id, id, "Rejected");
        Assert.Empty(await JudgesAsync(organizer, competition.Id));
    }

    [Fact]
    public async Task FromInEvaluationOnEveryDecisionIsRefused()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        var pendingId = await ApplyAsAsync(NewAccount(), competition);
        var acceptedId = await ApplyAsAsync(account, competition);
        await DecideOkAsync(organizer, competition.Id, acceptedId, "Accepted");
        await TransitionAsync(organizer, competition.Id, "InEvaluation");

        using var accept = await DecideAsync(organizer, competition.Id, pendingId, "Accepted");
        using var reject = await DecideAsync(organizer, competition.Id, acceptedId, "Rejected");

        await AssertProblemAsync(accept, HttpStatusCode.Conflict, "selection-frozen");
        await AssertProblemAsync(reject, HttpStatusCode.Conflict, "selection-frozen");
        using var judge = ClientFor(factory, account);
        Assert.True(Assert.Single(await MineAsync(judge)).GetProperty("selectionClosed").GetBoolean());
        Assert.Single(await JudgesAsync(organizer, competition.Id));
    }

    [Fact]
    public async Task AnotherOrganizersApplicationsAreNotFound()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var id = await ApplyAsAsync(NewAccount(), competition);
        using var stranger = OrganizerClient(factory);
        var strangers = await PublishAsync(stranger);

        using var list = await ListAsync(stranger, competition.Id);
        using var decide = await DecideAsync(stranger, competition.Id, id, "Accepted");
        using var crossed = await DecideAsync(stranger, strangers.Id, id, "Accepted");

        Assert.Equal(HttpStatusCode.NotFound, list.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, decide.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, crossed.StatusCode);
        Assert.Equal("Pending", Assert.Single(await ApplicationsAsync(organizer, competition.Id)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task AnAcceptedApplicantIsRecognisedByAccountNotByEmail()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        var id = await ApplyAsAsync(account, competition);
        await DecideOkAsync(organizer, competition.Id, id, "Accepted");
        var judgeId = await JudgeIdAsync(organizer, competition.Id, account.Email);
        using var created = await CreateTableAsync(organizer, competition.Id, "Mesa Uno", judgeId);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        using var sameAccount = ClientFor(factory, account with { Email = $"new-{account.Email}" });
        using var sameEmail = ClientFor(factory, account with { Sub = $"other-{account.Sub}" });

        Assert.Single((await GetJsonAsync(sameAccount, "/api/v1/me/tables")).EnumerateArray());
        Assert.Empty((await GetJsonAsync(sameEmail, "/api/v1/me/tables")).EnumerateArray());
    }

    [Fact]
    public async Task ApplyingWithTheVerifiedEmailOfAJudgeAddedByTheOrganizerIsBornAccepted()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        var judgeId = await RegisterAsync(organizer, competition, account.Email);
        using var judge = ClientFor(factory, account);

        using var response = await ApplyAsync(judge, competition.Slug);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("Accepted", (await JsonAsync(response)).GetProperty("status").GetString());
        Assert.Equal(judgeId, await JudgeIdAsync(organizer, competition.Id, account.Email));
    }

    [Fact]
    public async Task AnUnverifiedEmailIsNotLinkedUntilTheOrganizerAccepts()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount() with { EmailVerified = false };
        var judgeId = await RegisterAsync(organizer, competition, account.Email);
        using var judge = ClientFor(factory, account);
        using var created = await CreateTableAsync(organizer, competition.Id, "Mesa Vieja", judgeId);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Empty((await GetJsonAsync(judge, "/api/v1/me/tables")).EnumerateArray());

        var id = await ApplyOkAsync(judge, competition.Slug);
        Assert.Equal("Pending", Assert.Single(await MineAsync(judge)).GetProperty("status").GetString());

        await DecideOkAsync(organizer, competition.Id, id, "Accepted");

        Assert.Equal(judgeId, await JudgeIdAsync(organizer, competition.Id, account.Email));
        Assert.Single((await GetJsonAsync(judge, "/api/v1/me/tables")).EnumerateArray());
    }

    private async Task<Guid> ApplyAsAsync(Account account, Competition competition)
    {
        using var judge = ClientFor(factory, account);
        return await ApplyOkAsync(judge, competition.Slug);
    }

    private static async Task<Guid> RegisterAsync(HttpClient organizer, Competition competition, string email)
    {
        using var response = await organizer.PostAsJsonAsync(
            $"/api/v1/competitions/{competition.Id}/judges",
            new { emails = new[] { email } },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await JudgeIdAsync(organizer, competition.Id, email);
    }
}
