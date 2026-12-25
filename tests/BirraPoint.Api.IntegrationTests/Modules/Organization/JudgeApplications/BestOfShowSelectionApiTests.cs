using System.Net;
using System.Net.Http.Json;
using BirraPoint.Api.IntegrationTests.Modules.Organization.Import;
using BirraPoint.Api.IntegrationTests.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications.JudgeApplicationsApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications;

/// <summary>An entry is not valid for Best of Show while an accepted judge owns or collaborated on it, seated or not
/// (US56, FR-018, FR-226). Read right after each response: the mark changes with the request (SC-082).</summary>
public sealed class BestOfShowSelectionApiTests(ApiFactory factory) : ImportApiTestBase(factory), IClassFixture<ApiFactory>
{
    private static string NewEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@brew.example";

    [Fact]
    public async Task AcceptingMarksTheEntriesOfAnUnseatedJudgeAndRejectingClearsThem()
    {
        using var organizer = JudgeApplicationsApi.OrganizerClient(Factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        var owned = await SeedEntryAsync(Factory, competition.Id, account.Email);
        var collaborated = await SeedEntryAsync(Factory, competition.Id, NewEmail("brewer"), account.Email);
        var unrelated = await SeedEntryAsync(Factory, competition.Id, NewEmail("brewer"));
        var id = await ApplyAsAsync(account, competition);
        Assert.False(await NotValidForBosAsync(Factory, owned));

        await DecideOkAsync(organizer, competition.Id, id, "Accepted");

        Assert.True(await NotValidForBosAsync(Factory, owned));
        Assert.True(await NotValidForBosAsync(Factory, collaborated));
        Assert.False(await NotValidForBosAsync(Factory, unrelated));

        await DecideOkAsync(organizer, competition.Id, id, "Rejected");

        Assert.False(await NotValidForBosAsync(Factory, owned));
        Assert.False(await NotValidForBosAsync(Factory, collaborated));
    }

    [Fact]
    public async Task TheMarkStaysWhileAnotherAcceptedJudgeSharesTheEntry()
    {
        using var organizer = JudgeApplicationsApi.OrganizerClient(Factory);
        var competition = await PublishAsync(organizer);
        var (owner, collaborator) = (NewAccount(), NewAccount());
        var shared = await SeedEntryAsync(Factory, competition.Id, owner.Email, collaborator.Email);
        var ownerId = await ApplyAsAsync(owner, competition);
        var collaboratorId = await ApplyAsAsync(collaborator, competition);
        await DecideOkAsync(organizer, competition.Id, ownerId, "Accepted");
        await DecideOkAsync(organizer, competition.Id, collaboratorId, "Accepted");

        await DecideOkAsync(organizer, competition.Id, ownerId, "Rejected");
        Assert.True(await NotValidForBosAsync(Factory, shared));

        await DecideOkAsync(organizer, competition.Id, collaboratorId, "Rejected");
        Assert.False(await NotValidForBosAsync(Factory, shared));
    }

    [Fact]
    public async Task AnEntryImportedAfterTheJudgeWasAcceptedIsMarked()
    {
        using var organizer = JudgeApplicationsApi.OrganizerClient(Factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        await DecideOkAsync(organizer, competition.Id, await ApplyAsAsync(account, competition), "Accepted");
        await SetStandardCategoryAsync(organizer, competition.Id);
        var (importId, _) = await UploadBeerRowsAsync(organizer, competition.Id, BeerRow(email: account.Email));

        using var response = await ConsolidateBeerAsync(organizer, competition.Id, importId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var scope = Factory.Services.CreateAsyncScope();
        var entry = await scope.ServiceProvider.GetTestDb().BeerEntries
            .SingleAsync(e => e.CompetitionId == competition.Id, TestContext.Current.CancellationToken);
        Assert.True(entry.NotValidForBos);
    }

    [Fact]
    public async Task AJudgeAddedByTheOrganizerCountsAndSoDoesTheirCorrectedEmail()
    {
        using var organizer = JudgeApplicationsApi.OrganizerClient(Factory);
        var competition = await PublishAsync(organizer);
        var (first, second) = (NewEmail("first"), NewEmail("second"));
        var firstEntry = await SeedEntryAsync(Factory, competition.Id, first);
        var secondEntry = await SeedEntryAsync(Factory, competition.Id, second);

        using var registered = await organizer.PostAsJsonAsync(
            $"/api/v1/competitions/{competition.Id}/judges",
            new { emails = new[] { first } },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        Assert.True(await NotValidForBosAsync(Factory, firstEntry));

        var judgeId = await JudgeIdAsync(organizer, competition.Id, first);
        using var corrected = await organizer.PutAsJsonAsync(
            $"/api/v1/competitions/{competition.Id}/judges/{judgeId}",
            new { email = second },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, corrected.StatusCode);
        Assert.False(await NotValidForBosAsync(Factory, firstEntry));
        Assert.True(await NotValidForBosAsync(Factory, secondEntry));
    }

    private async Task<Guid> ApplyAsAsync(Account account, JudgeApplicationsApi.Competition competition)
    {
        using var judge = ClientFor(Factory, account);
        return await ApplyOkAsync(judge, competition.Slug);
    }
}
