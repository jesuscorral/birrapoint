using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Json;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications.JudgeApplicationsApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications;

/// <summary>
/// The races of US54 and US55. The test holds a row lock that the requests need, waits until each one is queued behind it
/// (or has answered) and only then releases it, so the requests really overlap.
/// </summary>
public sealed class JudgeApplicationRaceApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string CompetitionLock = "SELECT 1 FROM organization.\"Competitions\" WHERE \"Id\" = @id FOR UPDATE";
    private const string JudgeLock = "SELECT 1 FROM organization.\"Judges\" WHERE \"Id\" = @id FOR UPDATE";

    private const string ProfileLock = "SELECT 1 FROM organization.\"JudgeProfiles\" WHERE \"KeycloakUserId\" = "
        + "(SELECT \"KeycloakUserId\" FROM organization.\"JudgeApplications\" WHERE \"Id\" = @id) FOR UPDATE";

    [Fact]
    public async Task TwoApplicationsAtOnceStoreOneAndTheOtherConflicts()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var judge = ClientFor(factory, NewAccount());

        var responses = await OverlapAsync(
            CompetitionLock,
            competition.Id,
            () => ApplyAsync(judge, competition.Slug),
            () => ApplyAsync(judge, competition.Slug));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
        await AssertProblemAsync(
            responses.Single(r => r.StatusCode == HttpStatusCode.Conflict), HttpStatusCode.Conflict, "already-applied");
        Assert.Single(await ApplicationsAsync(organizer, competition.Id));
    }

    [Fact]
    public async Task WithdrawingWhileTheOrganizerAcceptsLetsOnlyOneWin()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var judge = ClientFor(factory, NewAccount());
        var id = await ApplyOkAsync(judge, competition.Slug);

        var responses = await OverlapAsync(
            CompetitionLock,
            competition.Id,
            () => DecideAsync(organizer, competition.Id, id, "Accepted"),
            () => WithdrawAsync(judge, id));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        var status = Assert.Single(await MineAsync(judge)).GetProperty("status").GetString();
        Assert.Equal(status == "Accepted" ? 1 : 0, (await JudgesAsync(organizer, competition.Id)).Count);
    }

    [Theory]
    [SuppressMessage("Reliability", "CA2025", Justification = "Every request is awaited before the clients are disposed.")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SeatingAndRejectingAtOnceNeverLeaveARejectedJudgeSeated(bool rejectFirst)
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        using var judge = ClientFor(factory, account);
        var id = await ApplyOkAsync(judge, competition.Slug);
        await DecideOkAsync(organizer, competition.Id, id, "Accepted");
        var judgeId = await JudgeIdAsync(organizer, competition.Id, account.Email);

        Func<Task<HttpResponseMessage>> reject = () => DecideAsync(organizer, competition.Id, id, "Rejected");
        Func<Task<HttpResponseMessage>> seat = () => CreateTableAsync(organizer, competition.Id, "Mesa", judgeId);
        var responses = await OverlapAsync(JudgeLock, judgeId, rejectFirst ? [reject, seat] : [seat, reject]);

        Assert.Single(responses, r => r.IsSuccessStatusCode);
        Assert.All(responses, r => Assert.True((int)r.StatusCode < 500, $"{r.StatusCode}"));

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        var isJudge = await db.Judges.AnyAsync(j => j.Id == judgeId, TestContext.Current.CancellationToken);
        var isSeated = await db.TableJudges.AnyAsync(
            t => t.JudgeId == judgeId && t.RemovedAt == null, TestContext.Current.CancellationToken);
        Assert.Equal(isJudge, isSeated);
    }

    /// <summary>A correction that goes first is held half way, on the profile it writes last, so an acceptance that did not
    /// wait for it would copy the earlier answer to the judge.</summary>
    [Theory]
    [SuppressMessage("Reliability", "CA2025", Justification = "Every request is awaited before the clients are disposed.")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AcceptingAndCorrectingAllergiesAtOnceLeaveTheApplicationAndItsJudgeAlike(bool correctFirst)
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        using var judge = ClientFor(factory, account);
        var version = (await FormAsync(judge, competition.Slug)).GetProperty("allergiesConsentVersion").GetString();
        object Declaring(string allergen) =>
            new { allergies = new { allergens = new[] { allergen }, consent = new { accepted = true, version } } };
        var id = await ApplyOkAsync(judge, competition.Slug, Declaring("Gluten"));
        Func<Task<HttpResponseMessage>> accept = () => DecideAsync(organizer, competition.Id, id, "Accepted");
        Func<Task<HttpResponseMessage>> correct = () => judge.PutAsJsonAsync(
            $"/api/v1/me/judge-applications/{id}/allergies", Declaring("Fish"), TestContext.Current.CancellationToken);
        var responses = correctFirst
            ? await OverlapAsync(ProfileLock, id, correct, accept)
            : await OverlapAsync(CompetitionLock, competition.Id, accept, correct);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
        foreach (var owner in new[]
        {
            Assert.Single(await ApplicationsAsync(organizer, competition.Id)),
            Assert.Single(await JudgesAsync(organizer, competition.Id)),
        })
        {
            Assert.Equal(
                "Fish", Assert.Single(owner.GetProperty("allergies").GetProperty("allergens").EnumerateArray()).GetString());
        }
    }

    /// <summary>Sends the requests in order while <paramref name="lockSql"/> is held on the row <paramref name="id"/>.</summary>
    [SuppressMessage("Security", "CA2100", Justification = "The statements are the constants above; the id is a parameter.")]
    private async Task<HttpResponseMessage[]> OverlapAsync(
        string lockSql, Guid id, params Func<Task<HttpResponseMessage>>[] requests)
    {
        var token = TestContext.Current.CancellationToken;
        var sent = new List<Task<HttpResponseMessage>>();
        await using (var connection = new NpgsqlConnection(factory.ConnectionString))
        {
            await connection.OpenAsync(token);
            await using var transaction = await connection.BeginTransactionAsync(token);
            await using (var command = new NpgsqlCommand(lockSql, connection, transaction))
            {
                command.Parameters.AddWithValue("id", id);
                Assert.NotNull(await command.ExecuteScalarAsync(token));
            }

            foreach (var request in requests)
            {
                sent.Add(request());
                await QueuedOrAnsweredAsync(sent);
            }

            await transaction.CommitAsync(token);
        }

        return await Task.WhenAll(sent);
    }

    private async Task QueuedOrAnsweredAsync(List<Task<HttpResponseMessage>> sent)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var queued = await MessagingDb.CountAsync(
                factory.ConnectionString,
                "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'");
            if (queued + sent.Count(t => t.IsCompleted) >= sent.Count)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);
        }
    }
}
