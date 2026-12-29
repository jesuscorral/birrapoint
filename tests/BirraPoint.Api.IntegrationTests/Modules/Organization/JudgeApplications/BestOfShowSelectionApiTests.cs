using BirraPoint.Api.IntegrationTests.TestHost;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications.JudgeApplicationsApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications;

/// <summary>An entry is not valid for Best of Show while an accepted judge owns or collaborated on it, seated or not
/// (US56, FR-018, FR-226). Read right after each response: the mark changes with the request (SC-082).</summary>
public sealed class BestOfShowSelectionApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static string NewEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@brew.example";

    [Fact]
    public async Task AcceptingMarksTheEntriesOfAnUnseatedJudgeAndRejectingClearsThem()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        var owned = await SeedEntryAsync(factory, competition.Id, account.Email);
        var collaborated = await SeedEntryAsync(factory, competition.Id, NewEmail("brewer"), account.Email);
        var unrelated = await SeedEntryAsync(factory, competition.Id, NewEmail("brewer"));
        var id = await ApplyAsAsync(account, competition);
        Assert.False(await NotValidForBosAsync(factory, owned));

        await DecideOkAsync(organizer, competition.Id, id, "Accepted");

        Assert.True(await NotValidForBosAsync(factory, owned));
        Assert.True(await NotValidForBosAsync(factory, collaborated));
        Assert.False(await NotValidForBosAsync(factory, unrelated));

        await DecideOkAsync(organizer, competition.Id, id, "Rejected");

        Assert.False(await NotValidForBosAsync(factory, owned));
        Assert.False(await NotValidForBosAsync(factory, collaborated));
    }

    [Fact]
    public async Task TheMarkStaysWhileAnotherAcceptedJudgeSharesTheEntry()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var (owner, collaborator) = (NewAccount(), NewAccount());
        var shared = await SeedEntryAsync(factory, competition.Id, owner.Email, collaborator.Email);
        var ownerId = await ApplyAsAsync(owner, competition);
        var collaboratorId = await ApplyAsAsync(collaborator, competition);
        await DecideOkAsync(organizer, competition.Id, ownerId, "Accepted");
        await DecideOkAsync(organizer, competition.Id, collaboratorId, "Accepted");

        await DecideOkAsync(organizer, competition.Id, ownerId, "Rejected");
        Assert.True(await NotValidForBosAsync(factory, shared));

        await DecideOkAsync(organizer, competition.Id, collaboratorId, "Rejected");
        Assert.False(await NotValidForBosAsync(factory, shared));
    }

    private async Task<Guid> ApplyAsAsync(Account account, JudgeApplicationsApi.Competition competition)
    {
        using var judge = ClientFor(factory, account);
        return await ApplyOkAsync(judge, competition.Slug);
    }
}
