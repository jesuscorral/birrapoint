using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using BuildingBlocks.EmailSender;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.Modules.Publication.Dispatch;

/// <summary>
/// A result email that cannot be sent is retried by the bus and its delivery shows it (FR-137, ADR-0047): the delivery is
/// <c>Pending</c> with the failed attempts counted between attempts, then <c>Failed</c> with the configured number of attempts
/// and the last error while the message ends in the consumer's <c>_error</c> queue; <c>POST .../dispatch/retries</c> sends it
/// again once the SMTP server is back and the delivery ends <c>Completed</c>; a retry of a delivery that is <c>Completed</c>
/// or already <c>Pending</c> is ignored (FR-041). Retry intervals are long enough that the <c>Pending</c> state between
/// attempts is observable.
/// </summary>
public sealed class ResultEmailFailureTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private const int ConfiguredAttempts = 3;
    private static readonly TimeSpan Slow = EventualAssert.PipelineTimeout;

    private MessagingHost NewHost() =>
        NewMessagingHost(settings: new Dictionary<string, string?>
        {
            ["Messaging:Retry:Attempts"] = ConfiguredAttempts.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Messaging:Retry:MinInterval"] = "00:00:01",
            ["Messaging:Retry:MaxInterval"] = "00:00:02",
            ["Messaging:Retry:Delta"] = "00:00:00.2",
        });

    private static FakeEmailSender EmailOf(MessagingHost host) =>
        (FakeEmailSender)host.Services.GetRequiredService<IEmailSender>();

    private Task<long> ErroredAsync(string queue) =>
        MessagingDb.CountAsync(
            ConnectionString, "SELECT coalesce(sum(errored), 0)::bigint FROM transport.queues WHERE queue_name = @queue", ("queue", queue));

    private static Task<HttpResponseMessage> RetryAsync(HttpClient organizer, Guid competitionId, params Guid[] participantIds) =>
        organizer.PostAsJsonAsync(
            $"/api/v1/competitions/{competitionId}/dispatch/retries", new { participantIds }, TestContext.Current.CancellationToken);

    /// <summary>Finalizes a one-entry competition whose participant's mailbox is down and waits until the delivery is
    /// <c>Failed</c>, returning every (status, attempts) pair seen on the way.</summary>
    private async Task<(ClosedCompetition Closed, ClosedEntry Entry, HashSet<(string Status, int Attempts)> Seen, long ErroredBefore, string Queue)>
        FailingRunAsync(MessagingHost host, HttpClient organizer, string prefix)
    {
        var closed = await SeedClosedCompetitionAsync(host.Factory, organizer, prefix);
        var entry = closed.Entries[0];
        EmailOf(host).FailFor(entry.ParticipantEmail);
        var queue = await MassTransitDb.ConsumerQueueOfAsync(ConnectionString, DispatchDb.SendResultEmailEntity);
        var erroredBefore = await ErroredAsync(queue);
        Assert.Equal(HttpStatusCode.OK, (await TransitionAsync(organizer, closed.CompetitionId, "Finalized")).StatusCode);

        var seen = new HashSet<(string, int)>();
        await EventualAssert.TrueAsync(async () =>
        {
            var delivery = await DispatchDb.DeliveryAsync(ConnectionString, closed.CompetitionId, entry.ParticipantId);
            if (delivery is null)
            {
                return false;
            }

            seen.Add((delivery.Status, delivery.Attempts));
            return delivery.Status == "Failed";
        }, "delivery Failed after the configured attempts", Slow);
        return (closed, entry, seen, erroredBefore, queue);
    }

    // FR-137: Pending with the attempts counted between attempts, then Failed with attempts, the last error and an _error row.
    [Fact]
    public async Task AnAlwaysFailingSmtpServerLeavesTheDeliveryPendingBetweenAttemptsThenFailedWithTheErrorAndTheMessageInTheErrorQueue()
    {
        await using var host = NewHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());

        var (closed, entry, seen, erroredBefore, queue) = await FailingRunAsync(host, organizer, "EmailFail");

        Assert.Contains(("Pending", 1), seen);
        Assert.Contains(("Pending", 2), seen);
        await EventualAssert.EqualAsync(erroredBefore + 1, () => ErroredAsync(queue), "message in the consumer's error queue", Slow);
        var delivery = Expect.NotNull(await DispatchDb.DeliveryAsync(ConnectionString, closed.CompetitionId, entry.ParticipantId));
        Assert.Equal("Failed", delivery.Status);
        Assert.Equal(ConfiguredAttempts, delivery.Attempts);
        Assert.False(string.IsNullOrWhiteSpace(delivery.LastError));
        Assert.Null(delivery.SentAt);
        Assert.Equal(0, EmailOf(host).SentCount(entry.ParticipantEmail));

        // Same contract as before the move: GET .../dispatch lists the participant with status, attempts and lastError.
        var response = await organizer.GetAsync(
            Urls.Rel($"/api/v1/competitions/{closed.CompetitionId}/dispatch"), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).EnumerateArray().ToList();
        var row = Assert.Single(rows);
        Assert.Equal(entry.ParticipantId, row.GetProperty("participantId").GetGuid());
        Assert.Equal(entry.ParticipantEmail, row.GetProperty("email").GetString());
        Assert.Equal("Failed", row.GetProperty("status").GetString());
        Assert.Equal(ConfiguredAttempts, row.GetProperty("attempts").GetInt32());
        Assert.Equal(delivery.LastError, row.GetProperty("lastError").GetString());
    }

    // FR-359: the sheets that named an erased judge are being made again.
    [Fact]
    public async Task AnEmailIsNeverSentWithoutItsSheets()
    {
        await using var host = NewHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var (closed, entry, _, _, _) = await FailingRunAsync(host, organizer, "NoSheets");
        EmailOf(host).Recover(entry.ParticipantEmail);
        await MessagingDb.ExecuteAsync(ConnectionString, "DELETE FROM publication.\"GeneratedScoreSheets\" WHERE \"BeerEntryId\" = @id", ("id", entry.EntryId));

        using var retry = await RetryAsync(organizer, closed.CompetitionId, entry.ParticipantId);

        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        await EventualAssert.TrueAsync(async () =>
        {
            var delivery = await DispatchDb.DeliveryAsync(ConnectionString, closed.CompetitionId, entry.ParticipantId);
            return delivery is { Status: "Failed" } && delivery.LastError!.Contains("being made again", StringComparison.Ordinal);
        }, "the delivery fails", Slow);
        Assert.Equal(0, EmailOf(host).SentCount(entry.ParticipantEmail));
    }

    // FR-137, FR-041: the retry sends again once SMTP is back; asking again for a Completed delivery sends nothing.
    [Fact]
    public async Task RetryingAFailedDeliveryAfterTheServerRecoversCompletesItAndAnotherRetryIsIgnored()
    {
        await using var host = NewHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var (closed, entry, _, _, _) = await FailingRunAsync(host, organizer, "EmailRetry");
        EmailOf(host).Recover(entry.ParticipantEmail);

        using (var retry = await RetryAsync(organizer, closed.CompetitionId, entry.ParticipantId))
        {
            Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        }

        await EventualAssert.EqualAsync(
            "Completed",
            async () => (await DispatchDb.DeliveryAsync(ConnectionString, closed.CompetitionId, entry.ParticipantId))!.Status,
            "retried delivery Completed", Slow);
        await EventualAssert.OutboxDrainedAsync(ConnectionString, Slow);
        var completed = Expect.NotNull(await DispatchDb.DeliveryAsync(ConnectionString, closed.CompetitionId, entry.ParticipantId));
        Assert.Equal(0, completed.Attempts);
        Assert.Null(completed.LastError);
        Assert.NotNull(completed.SentAt);
        Assert.Equal(1, EmailOf(host).SentCount(entry.ParticipantEmail));

        using (var again = await RetryAsync(organizer, closed.CompetitionId, entry.ParticipantId))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }

        await EventualAssert.OutboxDrainedAsync(ConnectionString, Slow);
        Assert.Equal(1, EmailOf(host).SentCount(entry.ParticipantEmail));
        Assert.Equal("Completed", (await DispatchDb.DeliveryAsync(ConnectionString, closed.CompetitionId, entry.ParticipantId))!.Status);
    }

    private const int ConcurrentRetries = 5;

    // FR-041: several retries for the same Failed delivery arriving together start one new round. With the outbox held the
    // staged messages stay visible, so the duplicate send shows whatever the consumer timing is.
    [Fact]
    public async Task ConcurrentRetriesOfAFailedDeliveryStageASingleSendMessage()
    {
        await using var host = NewMessagingHost(holdOutbox: true);
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(organizer, "RetryRaceStaged");
        var participantId = await SeedParticipantAsync(host.Services, competitionId, "Racing Brewer", NewEmail("race"));
        await DispatchDb.SeedDeliveryAsync(ConnectionString, competitionId, participantId, "Failed", attempts: ConfiguredAttempts, lastError: "boom");

        var responses = await Task.WhenAll(Enumerable.Range(0, ConcurrentRetries)
            .Select(_ => RetryAsync(organizer, competitionId, participantId)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, await MassTransitDb.OutboxRowCountAsync(ConnectionString, DispatchDb.SendResultEmailEntity, competitionId));
    }

    // FR-041, FR-137: the same race end to end: one result email, the delivery ends Completed.
    [Fact]
    public async Task ConcurrentRetriesOfAFailedDeliverySendOneEmailAndEndCompleted()
    {
        await using var host = NewHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var (closed, entry, _, _, _) = await FailingRunAsync(host, organizer, "EmailRetryRace");
        EmailOf(host).Recover(entry.ParticipantEmail);

        var responses = await Task.WhenAll(Enumerable.Range(0, ConcurrentRetries)
            .Select(_ => RetryAsync(organizer, closed.CompetitionId, entry.ParticipantId)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        await EventualAssert.EqualAsync(
            "Completed",
            async () => (await DispatchDb.DeliveryAsync(ConnectionString, closed.CompetitionId, entry.ParticipantId))!.Status,
            "retried delivery Completed", Slow);
        await EventualAssert.OutboxDrainedAsync(ConnectionString, Slow);
        Assert.Equal(1, EmailOf(host).SentCount(entry.ParticipantEmail));
    }

    // FR-041: only Failed deliveries are retried; a Pending one (a message is already on its way) is left alone and no
    // second message is published for it.
    [Fact]
    public async Task RetryingAPendingDeliveryDoesNothing()
    {
        await using var host = NewHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(organizer, "RetryPending");
        var email = NewEmail("pending");
        var participantId = await SeedParticipantAsync(host.Services, competitionId, "Pending Brewer", email);
        await DispatchDb.SeedDeliveryAsync(ConnectionString, competitionId, participantId, "Pending", attempts: 1, lastError: "earlier failure");

        using (var retry = await RetryAsync(organizer, competitionId, participantId))
        {
            Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        }

        await EventualAssert.OutboxDrainedAsync(ConnectionString, Slow);
        Assert.Equal(0, EmailOf(host).SentCount(email));
        var delivery = Expect.NotNull(await DispatchDb.DeliveryAsync(ConnectionString, competitionId, participantId));
        Assert.Equal("Pending", delivery.Status);
        Assert.Equal(1, delivery.Attempts);
        Assert.Equal("earlier failure", delivery.LastError);
        Assert.Equal(0, await MassTransitDb.OutboxRowCountAsync(ConnectionString, DispatchDb.SendResultEmailEntity, competitionId));
    }

    // Boundary: a competition of another organizer is never revealed (404), whatever the delivery state.
    [Fact]
    public async Task RetryingForACompetitionOfAnotherOrganizerIs404()
    {
        await using var host = NewHost();
        using var owner = OrganizerClient(host.Factory, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(owner, "RetryForeign");
        var participantId = await SeedParticipantAsync(host.Services, competitionId, "Brewer", NewEmail("foreign"));
        await DispatchDb.SeedDeliveryAsync(ConnectionString, competitionId, participantId, "Failed", attempts: ConfiguredAttempts, lastError: "boom");
        using var other = OrganizerClient(host.Factory, NewOrganizerSub());

        using var response = await RetryAsync(other, competitionId, participantId);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await EventualAssert.OutboxDrainedAsync(ConnectionString, Slow);
        Assert.Equal("Failed", (await DispatchDb.DeliveryAsync(ConnectionString, competitionId, participantId))!.Status);
    }
}
