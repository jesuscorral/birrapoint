using System.Net;
using System.Net.Http.Json;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.MyBeersApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Entries;

/// <summary>Withdrawing a beer and the moments when a beer can no longer be changed (US64, FR-266, FR-271, FR-274).</summary>
public sealed class WithdrawBeerApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task AWithdrawnBeerStaysOnThePageForGoodAndTheWithdrawalIsAuditedOnce()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        using var brewer = ClientFor(factory, account);
        var beer = Beer(competition);
        beer["collaboratorEmails"] = new[] { "amiga@brew.example" };
        var id = await RegisterOneAsync(brewer, competition.Slug, beer);

        await WithdrawOkAsync(brewer, id);
        await WithdrawOkAsync(brewer, id);

        var mine = await MineAsync(brewer, id);
        Assert.Equal("Withdrawn", mine.GetProperty("status").GetString());
        Assert.Equal("withdrawn", mine.GetProperty("lockedReason").GetString());
        Assert.Equal("Lupulo Feroz", mine.GetProperty("beerName").GetString());
        Assert.Equal(["amiga@brew.example"], mine.GetProperty("collaboratorEmails").EnumerateArray().Select(e => e.GetString()));

        using var edit = await PutAsync(brewer, id, Change(competition, mine.GetProperty("version").GetInt32()));
        Assert.Equal("withdrawn", await AssertLockedAsync(edit));
        Assert.Equal(("Withdrawn", "Lupulo Feroz", false), await StoredAsync(factory, id));

        await using var scope = factory.Services.CreateAsyncScope();
        var audit = Assert.Single(await scope.ServiceProvider.GetTestDb().AuditLogs.AsNoTracking()
            .Where(a => a.EntityId == id.ToString())
            .ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(account.Sub, audit.ActorUserId);
        Assert.DoesNotContain("amiga@brew.example", audit.DataJson ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ABeerAtATableCanBeNeitherEditedNorWithdrawn()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var id = await RegisterOneAsync(brewer, competition.Slug, Beer(competition));
        var version = await VersionAsync(brewer, id);
        await SeatOkAsync(organizer, competition.Id, id);

        using var edit = await PutAsync(brewer, id, Change(competition, version));
        using var withdraw = await WithdrawAsync(brewer, id);

        Assert.Equal("at-table", await AssertLockedAsync(edit));
        Assert.Equal("at-table", await AssertLockedAsync(withdraw));
        Assert.Equal("at-table", (await MineAsync(brewer, id)).GetProperty("lockedReason").GetString());
        Assert.Equal(("Registered", "Lupulo Feroz", true), await StoredAsync(factory, id));
    }

    [Theory]
    [InlineData("window")]
    [InlineData("state")]
    public async Task OnceRegistrationIsOverNothingCanBeChanged(string how)
    {
        var token = TestContext.Current.CancellationToken;
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var id = await RegisterOneAsync(brewer, competition.Slug, Beer(competition));
        var version = await VersionAsync(brewer, id);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var competitions = scope.ServiceProvider.GetTestDb().Competitions.Where(c => c.Id == competition.Id);
            var yesterday = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-2);
            _ = how == "window"
                ? await competitions.ExecuteUpdateAsync(s => s.SetProperty(c => c.EndRegistration, yesterday), token)
                : await competitions.ExecuteUpdateAsync(s => s.SetProperty(c => c.State, CompetitionState.InEvaluation), token);
        }

        using var edit = await PutAsync(brewer, id, Change(competition, version));
        using var withdraw = await WithdrawAsync(brewer, id);

        Assert.Equal("registration-closed", await AssertLockedAsync(edit));
        Assert.Equal("registration-closed", await AssertLockedAsync(withdraw));
        var list = Assert.Single(await MineAsync(brewer));
        Assert.False(list.GetProperty("canAdd").GetBoolean());
        Assert.Equal("registration-closed", list.GetProperty("entries")[0].GetProperty("lockedReason").GetString());
        Assert.Equal(("Registered", "Lupulo Feroz", false), await StoredAsync(factory, id));
    }

    [Fact]
    public async Task AnotherBrewersBeerAnswersLikeOneThatDoesNotExist()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var owner = ClientFor(factory, NewAccount());
        using var other = ClientFor(factory, NewAccount());
        var id = await RegisterOneAsync(owner, competition.Slug, Beer(competition));
        var version = await VersionAsync(owner, id);

        foreach (var target in new[] { id, Guid.NewGuid() })
        {
            using var read = await MyBeersApi.GetAsync(other, target);
            using var edit = await PutAsync(other, target, Change(competition, version));
            using var withdraw = await WithdrawAsync(other, target);

            Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, edit.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, withdraw.StatusCode);
        }

        Assert.Empty(await MineAsync(other));
        Assert.Equal(("Registered", "Lupulo Feroz", false), await StoredAsync(factory, id));
    }

    [Fact]
    public async Task OnlyBrewersReachTheirBeers()
    {
        using var anonymous = factory.CreateClient();
        using var judge = ClientFor(factory, NewAccount("judge"), "JUDGE");

        using var anonymousList = await anonymous.GetAsync(Urls.Rel(MinePath), TestContext.Current.CancellationToken);
        using var judgeList = await judge.GetAsync(Urls.Rel(MinePath), TestContext.Current.CancellationToken);
        using var judgeWithdraw = await WithdrawAsync(judge, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Unauthorized, anonymousList.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, judgeList.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, judgeWithdraw.StatusCode);
    }
}
