using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.MyBeersApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Entries;

/// <summary>A withdrawn beer counts for no limit and appears nowhere else (FR-272), one test per place.</summary>
public sealed class WithdrawnBeerApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly string[] DarkStyles = ["20C"];

    [Fact]
    public async Task ItsPlaceIsFreeForAnotherBrewerAndThePublicPagesSayOpenAgain()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer, entryLimit: 1);
        using var anonymous = factory.CreateClient();
        using var brewer = ClientFor(factory, NewAccount());
        using var next = ClientFor(factory, NewAccount());
        var id = await RegisterOneAsync(brewer, competition.Slug, Beer(competition));
        Assert.False(Assert.Single(await MineAsync(brewer)).GetProperty("canAdd").GetBoolean());
        Assert.Equal(("Full", "Full"), await PublicStatesAsync(anonymous, competition.Slug));

        await WithdrawOkAsync(brewer, id);

        Assert.Equal(("Open", "Open"), await PublicStatesAsync(anonymous, competition.Slug));
        Assert.Equal(1, (await FormAsync(next, competition.Slug)).GetProperty("placesLeft").GetInt32());
        Assert.True(Assert.Single(await MineAsync(brewer)).GetProperty("canAdd").GetBoolean());
        await RegisterOkAsync(next, competition.Slug, [Beer(competition, "Relevo")]);
    }

    [Fact]
    public async Task ItDoesNotCountForTheTenBeersOfTheBrewer()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        await RegisterOkAsync(
            brewer, competition.Slug, [.. Enumerable.Range(0, 10).Select(i => Beer(competition, $"Cerveza {i}"))]);
        var id = (await EntriesAsync(factory, competition.Id))[0].Id;
        Assert.False(Assert.Single(await MineAsync(brewer)).GetProperty("canAdd").GetBoolean());

        await WithdrawOkAsync(brewer, id);

        Assert.Equal(1, (await FormAsync(brewer, competition.Slug)).GetProperty("beersLeft").GetInt32());
        Assert.True(Assert.Single(await MineAsync(brewer)).GetProperty("canAdd").GetBoolean());
        await RegisterOkAsync(brewer, competition.Slug, [Beer(competition, "Relevo")]);
    }

    [Fact]
    public async Task TheOrganizerNeitherSeesItNorCanSeatIt()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var withdrawn = await RegisterOneAsync(brewer, competition.Slug, Beer(competition, "Retirada"));
        var kept = await RegisterOneAsync(brewer, competition.Slug, Beer(competition, "Sigue"));

        await WithdrawOkAsync(brewer, withdrawn);

        var listed = await GetJsonAsync(organizer, $"/api/v1/competitions/{competition.Id}/entries");
        Assert.Equal([kept], listed.EnumerateArray().Select(e => e.GetProperty("id").GetGuid()));
        using var seat = await SeatAsync(organizer, competition.Id, withdrawn);
        Assert.Equal(HttpStatusCode.BadRequest, seat.StatusCode);
        Assert.False((await StoredAsync(factory, withdrawn)).Seated);
    }

    [Fact]
    public async Task ItIsInNoConflictOfInterestNoResultsAndItsOwnerWithNoBeerLeftGetsNoEmail()
    {
        var token = TestContext.Current.CancellationToken;
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var gone = NewAccount();
        var stays = NewAccount();
        using var goneBrewer = ClientFor(factory, gone);
        using var staysBrewer = ClientFor(factory, stays);
        var withdrawn = await RegisterOneAsync(goneBrewer, competition.Slug, Beer(competition, "Retirada"));
        var kept = await RegisterOneAsync(staysBrewer, competition.Slug, Beer(competition, "Sigue"));
        var judgeId = await SeedJudgeAsync(competition.Id, gone.Email);

        await WithdrawOkAsync(goneBrewer, withdrawn);

        await using var scope = factory.Services.CreateAsyncScope();
        var checker = scope.ServiceProvider.GetRequiredService<IConflictOfInterestChecker>();
        Assert.Empty((await checker.GetEntriesOwnedByJudgesAsync(competition.Id, [judgeId], token))[judgeId]);
        Assert.Empty(await checker.FindConflictsAsync(competition.Id, [judgeId], [withdrawn], token));

        var results = scope.ServiceProvider.GetRequiredService<IResultRecipients>();
        Assert.Equal([kept], (await results.GetEntriesAsync(competition.Id, token)).Select(e => e.EntryId));
        var participant = Assert.Single(await ParticipantsAsync(factory, competition.Id), p => p.Email == gone.Email);
        Assert.Empty(await results.GetParticipantEntriesAsync(participant.Id, token));
        Assert.Equal([stays.Email], (await results.GetRecipientsAsync(competition.Id, token)).Select(r => r.Email));
    }

    [Fact]
    public async Task ACategoryThatOnlyHasWithdrawnBeersCanBeRemovedAndTheyKeepTheStyle()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var id = await RegisterOneAsync(brewer, competition.Slug, Beer(competition));
        await WithdrawOkAsync(brewer, id);

        using var response = await organizer.PutAsJsonAsync(
            $"/api/v1/competitions/{competition.Id}/categories",
            new { categories = new[] { new { name = "Oscuras", displayOrder = 0, styleCodes = DarkStyles } } },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var mine = await MineAsync(brewer, id);
        Assert.Null(Text(mine, "categoryName"));
        Assert.Equal("21A", mine.GetProperty("styleCode").GetString());
    }

    private async Task<Guid> SeedJudgeAsync(Guid competitionId, string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        var judge = new Judge { CompetitionId = competitionId, Email = email, DisplayName = "Juez", KeycloakUserId = $"kc-{Guid.NewGuid():N}" };
        db.Judges.Add(judge);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return judge.Id;
    }

    /// <summary>The registration state of one competition in the public list and in its detail.</summary>
    private static async Task<(string?, string?)> PublicStatesAsync(HttpClient anonymous, string slug)
    {
        var list = await GetJsonAsync(anonymous, "/api/v1/public/competitions");
        var item = Assert.Single(list.EnumerateArray(), c => c.GetProperty("slug").GetString() == slug);
        var detail = await GetJsonAsync(anonymous, $"/api/v1/public/competitions/{slug}");
        return (item.GetProperty("registrationState").GetString(), detail.GetProperty("registrationState").GetString());
    }
}
