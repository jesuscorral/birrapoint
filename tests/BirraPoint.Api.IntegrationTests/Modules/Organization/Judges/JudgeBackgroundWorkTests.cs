using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Judges.Jobs;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.EmailSender;
using BuildingBlocks.Keycloak.Admin;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Judges;

/// <summary>
/// Judge provisioning and invitation delivery run as module-internal messages and consumers on the shared bus
/// (FR-140, FR-141, SC-048, ADR-0047): registering judges provisions each exactly once and sends no email; a registration
/// whose transaction does not commit provisions nobody; a redelivered message has one effect; a resend sends exactly one
/// more email; a failing SMTP server leaves the invitation <c>Failed</c> with the configured number of attempts and the
/// message in the consumer's <c>_error</c> queue. Every scenario runs on a host derived from the class factory (never the
/// factory's own host, which would compete for the same queues) over the real transport.
/// </summary>
public sealed class JudgeBackgroundWorkTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private const int ConfiguredAttempts = 3;
    private const string SendInvitationEntity = "organization.send-invitation";
    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(30);

    private MessagingHost NewHost() =>
        NewMessagingHost(settings: new Dictionary<string, string?>
        {
            ["Messaging:Retry:Attempts"] = ConfiguredAttempts.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Messaging:Retry:MinInterval"] = "00:00:00.2",
            ["Messaging:Retry:MaxInterval"] = "00:00:00.5",
            ["Messaging:Retry:Delta"] = "00:00:00.2",
        });

    private static FakeKeycloakAdminClient KeycloakOf(MessagingHost host) =>
        (FakeKeycloakAdminClient)host.Services.GetRequiredService<IKeycloakAdminClient>();

    private static FakeEmailSender EmailOf(MessagingHost host) =>
        (FakeEmailSender)host.Services.GetRequiredService<IEmailSender>();

    private static async Task<List<(Guid Id, string Email)>> RegisterAsync(HttpClient organizer, Guid competitionId, int count)
    {
        var emails = Enumerable.Range(0, count).Select(_ => NewEmail("bg")).ToArray();
        using var response = await organizer.PostAsJsonAsync(
            $"/api/v1/competitions/{competitionId}/judges", new { emails }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return [.. body.GetProperty("created").EnumerateArray()
            .Select(j => (j.GetProperty("id").GetGuid(), j.GetProperty("email").GetString()!))];
    }

    private static Task<HttpResponseMessage> NotifyAsync(HttpClient organizer, Guid competitionId) =>
        organizer.PostAsync(Urls.Rel($"/api/v1/competitions/{competitionId}/judges/notify"), null, TestContext.Current.CancellationToken);

    private static Task<HttpResponseMessage> ResendAsync(HttpClient organizer, Guid competitionId, Guid judgeId) =>
        organizer.PostAsync(Urls.Rel($"/api/v1/competitions/{competitionId}/judges/{judgeId}/invitation"), null, TestContext.Current.CancellationToken);

    private sealed record InvitationRow(string Status, int Attempts, string? LastError, DateTimeOffset? SentAt, DateTimeOffset? SendQueuedAt);

    private async Task<InvitationRow> InvitationOfAsync(Guid judgeId)
    {
        await using var connection = await MessagingDb.OpenAsync(ConnectionString);
        await using var command = new NpgsqlCommand(
            "SELECT \"Status\", \"Attempts\", \"LastError\", \"SentAt\", \"SendQueuedAt\" FROM organization.\"Invitations\" WHERE \"JudgeId\" = @id",
            connection);
        command.Parameters.AddWithValue("id", judgeId);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken), $"No invitation for judge {judgeId}.");
        return new InvitationRow(
            reader.GetString(0), reader.GetInt32(1),
            await reader.IsDBNullAsync(2, TestContext.Current.CancellationToken) ? null : reader.GetString(2),
            await reader.IsDBNullAsync(3, TestContext.Current.CancellationToken)
                ? null : await reader.GetFieldValueAsync<DateTimeOffset>(3, TestContext.Current.CancellationToken),
            await reader.IsDBNullAsync(4, TestContext.Current.CancellationToken)
                ? null : await reader.GetFieldValueAsync<DateTimeOffset>(4, TestContext.Current.CancellationToken));
    }

    /// <summary>The state an invitation is in after Notify or Resend queued its send, without going through them.</summary>
    private Task MarkSendQueuedAsync(Guid judgeId) =>
        MessagingDb.ExecuteAsync(
            ConnectionString,
            "UPDATE organization.\"Invitations\" SET \"SendQueuedAt\" = now() WHERE \"JudgeId\" = @id", ("id", judgeId));

    /// <summary>The stamp the queued send carries: the invitation's current <c>SendQueuedAt</c>, as stored.</summary>
    private async Task<DateTimeOffset> QueuedAtOfAsync(Guid judgeId) =>
        (await InvitationOfAsync(judgeId)).SendQueuedAt ?? throw new InvalidOperationException($"The send of judge {judgeId} is not queued.");

    private Task<long> ErroredAsync(string queue) =>
        MessagingDb.CountAsync(
            ConnectionString, "SELECT coalesce(sum(errored), 0)::bigint FROM transport.queues WHERE queue_name = @queue", ("queue", queue));

    // FR-140: one provisioning call per judge, and registering never sends an email (the organizer's Notify does).
    [Fact]
    public async Task RegisteringJudgesProvisionsEachOneOnceAndSendsNoEmail()
    {
        await using var host = NewHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(organizer);

        var judges = await RegisterAsync(organizer, competitionId, 2);

        await EventualAssert.TrueAsync(
            () => Task.FromResult(judges.All(j => KeycloakOf(host).EnsureCallCount(j.Email) >= 1)), "both judges provisioned", Slow);
        await EventualAssert.OutboxDrainedAsync(ConnectionString);
        Assert.All(judges, j =>
        {
            Assert.Equal(1, KeycloakOf(host).EnsureCallCount(j.Email));
            Assert.Equal(0, EmailOf(host).SentCount(j.Email));
        });
        foreach (var judge in judges)
        {
            var invitation = await InvitationOfAsync(judge.Id);
            Assert.Equal("Pending", invitation.Status);
            Assert.Null(invitation.SendQueuedAt);
        }
    }

    // FR-140, FR-096: the message is staged in the registration's transaction; when that transaction fails to commit,
    // no judge exists and nothing is provisioned.
    [Fact]
    public async Task ARegistrationWhoseTransactionFailsToCommitProvisionsNobody()
    {
        await using var host = NewMessagingHost(configureServices: services =>
            services.ConfigureDbContext<OrganizationDbContext>(options => options.AddInterceptors(new FailJudgeCommitInterceptor())));
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(organizer);
        var email = NewEmail("rollback");

        using var response = await organizer.PostAsJsonAsync(
            $"/api/v1/competitions/{competitionId}/judges", new { emails = new[] { email } }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(0, await MessagingDb.CountAsync(
            ConnectionString, "SELECT count(*) FROM organization.\"Judges\" WHERE \"CompetitionId\" = @id", ("id", competitionId)));
        await EventualAssert.OutboxDrainedAsync(ConnectionString);
        Assert.Equal(0, KeycloakOf(host).EnsureCallCount(email));
    }

    // FR-141, SC-048: the same message id delivered three times calls Keycloak once.
    [Fact]
    public async Task TheSameProvisioningMessageDeliveredThreeTimesCallsKeycloakOnce()
    {
        await using var host = NewHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(organizer);
        var email = NewEmail("dup");
        var judgeId = await SeedJudgeAsync(host.Services, competitionId, email);
        var messageId = Guid.NewGuid();

        for (var i = 0; i < 3; i++)
        {
            await PublishWithIdAsync(host.Services, new ProvisionJudgeAccount(judgeId), messageId);
        }

        await EventualAssert.TrueAsync(() => Task.FromResult(KeycloakOf(host).EnsureCallCount(email) >= 1), "provisioned", Slow);
        await AwaitConsumedAsync(messageId);
        await EventualAssert.OutboxDrainedAsync(ConnectionString);
        Assert.Equal(1, KeycloakOf(host).EnsureCallCount(email));
    }

    // R-151-5: provisioning only acts while the invitation is still Pending, so a stale message after the invitation was
    // sent never resets a live password.
    [Fact]
    public async Task ProvisioningAfterTheInvitationWasSentCallsKeycloakNoMore()
    {
        await using var host = NewHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(organizer);
        var email = NewEmail("stale");
        var judgeId = await SeedJudgeAsync(host.Services, competitionId, email);
        await MarkSendQueuedAsync(judgeId);
        var sent = Guid.NewGuid();
        await PublishWithIdAsync(host.Services, new SendInvitation(competitionId, judgeId, await QueuedAtOfAsync(judgeId)), sent);
        await EventualAssert.EqualAsync("Sent", async () => (await InvitationOfAsync(judgeId)).Status, "invitation sent", Slow);
        await AwaitConsumedAsync(sent);
        var callsAfterSend = KeycloakOf(host).EnsureCallCount(email);

        var stale = Guid.NewGuid();
        await PublishWithIdAsync(host.Services, new ProvisionJudgeAccount(judgeId), stale);
        await AwaitConsumedAsync(stale);
        await EventualAssert.OutboxDrainedAsync(ConnectionString);

        Assert.Equal(callsAfterSend, KeycloakOf(host).EnsureCallCount(email));
    }

    // FR-140, R-151-5: once the send is queued the send's own Keycloak call issues the password that is emailed; a
    // provisioning message arriving before or after the send must not reset it.
    [Fact]
    public async Task ProvisioningAfterTheSendWasQueuedNeverResetsThePasswordTheEmailCarries()
    {
        await using var host = NewHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(organizer);
        var email = NewEmail("queued");
        var judgeId = await SeedJudgeAsync(host.Services, competitionId, email);
        await MarkSendQueuedAsync(judgeId);

        var before = Guid.NewGuid();
        await PublishWithIdAsync(host.Services, new ProvisionJudgeAccount(judgeId), before);
        await AwaitConsumedAsync(before);
        await EventualAssert.OutboxDrainedAsync(ConnectionString);
        Assert.Equal(0, KeycloakOf(host).EnsureCallCount(email));

        var sent = Guid.NewGuid();
        await PublishWithIdAsync(host.Services, new SendInvitation(competitionId, judgeId, await QueuedAtOfAsync(judgeId)), sent);
        await EventualAssert.EqualAsync("Sent", async () => (await InvitationOfAsync(judgeId)).Status, "invitation sent", Slow);
        await AwaitConsumedAsync(sent);

        var after = Guid.NewGuid();
        await PublishWithIdAsync(host.Services, new ProvisionJudgeAccount(judgeId), after);
        await AwaitConsumedAsync(after);
        await EventualAssert.OutboxDrainedAsync(ConnectionString);

        Assert.Equal(1, KeycloakOf(host).EnsureCallCount(email));
        Assert.Equal(1, KeycloakOf(host).PasswordResetCallCount(email));
        var mail = Assert.Single(EmailOf(host).Sent, m => string.Equals(m.ToEmail, email, StringComparison.OrdinalIgnoreCase));
        Assert.Contains("Fake-Temp-Password-1!", mail.HtmlBody, StringComparison.Ordinal);
    }

    // FR-140: a resend sends exactly one more email and leaves the invitation Sent with no queued marker.
    [Fact]
    public async Task ResendSendsExactlyOneMoreEmailAndClearsTheQueuedMarker()
    {
        await using var host = NewHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(organizer);
        var (judgeId, email) = Assert.Single(await RegisterAsync(organizer, competitionId, 1));
        using (var notify = await NotifyAsync(organizer, competitionId))
        {
            Assert.Equal(HttpStatusCode.OK, notify.StatusCode);
        }

        await EventualAssert.EqualAsync(1, () => Task.FromResult(EmailOf(host).SentCount(email)), "first email", Slow);
        await EventualAssert.EqualAsync("Sent", async () => (await InvitationOfAsync(judgeId)).Status, "invitation Sent", Slow);

        using (var resend = await ResendAsync(organizer, competitionId, judgeId))
        {
            Assert.True(resend.IsSuccessStatusCode, $"Unexpected {(int)resend.StatusCode}.");
        }

        await EventualAssert.EqualAsync(2, () => Task.FromResult(EmailOf(host).SentCount(email)), "second email", Slow);
        await EventualAssert.OutboxDrainedAsync(ConnectionString);
        Assert.Equal(2, EmailOf(host).SentCount(email));
        var invitation = await InvitationOfAsync(judgeId);
        Assert.Equal("Sent", invitation.Status);
        Assert.NotNull(invitation.SentAt);
        Assert.Null(invitation.SendQueuedAt);
    }

    // FR-141, SC-048: the same invitation message delivered three times sends one email.
    [Fact]
    public async Task TheSameInvitationMessageDeliveredThreeTimesSendsOneEmail()
    {
        await using var host = NewHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(organizer);
        var email = NewEmail("dup-send");
        var judgeId = await SeedJudgeAsync(host.Services, competitionId, email);
        await MarkSendQueuedAsync(judgeId);
        var queuedAt = await QueuedAtOfAsync(judgeId);
        var messageId = Guid.NewGuid();

        for (var i = 0; i < 3; i++)
        {
            await PublishWithIdAsync(host.Services, new SendInvitation(competitionId, judgeId, queuedAt), messageId);
        }

        await EventualAssert.EqualAsync(1, () => Task.FromResult(EmailOf(host).SentCount(email)), "email sent", Slow);
        await AwaitConsumedAsync(messageId);
        await EventualAssert.OutboxDrainedAsync(ConnectionString);
        Assert.Equal(1, EmailOf(host).SentCount(email));
        var invitation = await InvitationOfAsync(judgeId);
        Assert.Equal("Sent", invitation.Status);
        Assert.Null(invitation.SendQueuedAt);
    }

    // R-151-5: the consumer sends only for an invitation whose send was queued; a stale or duplicate publish for any
    // other invitation sends nothing.
    [Fact]
    public async Task AnInvitationMessageForAnInvitationThatIsNotQueuedSendsNothing()
    {
        await using var host = NewHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(organizer);
        var email = NewEmail("not-queued");
        var judgeId = await SeedJudgeAsync(host.Services, competitionId, email);
        var messageId = Guid.NewGuid();

        await PublishWithIdAsync(host.Services, new SendInvitation(competitionId, judgeId, DateTimeOffset.UtcNow), messageId);

        await AwaitConsumedAsync(messageId);
        await EventualAssert.OutboxDrainedAsync(ConnectionString);
        Assert.Equal(0, EmailOf(host).SentCount(email));
        Assert.Equal("Pending", (await InvitationOfAsync(judgeId)).Status);
    }

    // FR-141, R-151-5: a message carries the stamp of the send it was queued for. After a resend re-stamped the invitation,
    // a message with the old stamp sends nothing and leaves the queued send alone; the one with the current stamp sends once.
    [Fact]
    public async Task AMessageCarryingASupersededQueuedStampSendsNothingAndTheCurrentOneSendsOnce()
    {
        await using var host = NewHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(organizer);
        var email = NewEmail("restamp");
        var judgeId = await SeedJudgeAsync(host.Services, competitionId, email);
        await MarkSendQueuedAsync(judgeId);
        var oldStamp = await QueuedAtOfAsync(judgeId);
        // A resend re-stamps the queued send; set directly so the test controls when its message is delivered.
        await MessagingDb.ExecuteAsync(
            ConnectionString,
            "UPDATE organization.\"Invitations\" SET \"SendQueuedAt\" = \"SendQueuedAt\" + interval '1 second' WHERE \"JudgeId\" = @id",
            ("id", judgeId));
        var currentStamp = await QueuedAtOfAsync(judgeId);
        Assert.NotEqual(oldStamp, currentStamp);

        var stale = Guid.NewGuid();
        await PublishWithIdAsync(host.Services, new SendInvitation(competitionId, judgeId, oldStamp), stale);
        await AwaitConsumedAsync(stale);
        await EventualAssert.OutboxDrainedAsync(ConnectionString);

        Assert.Equal(0, EmailOf(host).SentCount(email));
        var afterStale = await InvitationOfAsync(judgeId);
        Assert.Equal("Pending", afterStale.Status);
        Assert.Equal(currentStamp, afterStale.SendQueuedAt);

        var current = Guid.NewGuid();
        await PublishWithIdAsync(host.Services, new SendInvitation(competitionId, judgeId, currentStamp), current);
        await EventualAssert.EqualAsync(1, () => Task.FromResult(EmailOf(host).SentCount(email)), "email sent", Slow);
        await AwaitConsumedAsync(current);
        await EventualAssert.OutboxDrainedAsync(ConnectionString);
        Assert.Equal(1, EmailOf(host).SentCount(email));
        Assert.Equal("Sent", (await InvitationOfAsync(judgeId)).Status);
    }

    // FR-141, SC-048: with SMTP always failing, each attempt leaves the invitation Failed and counts, the final attempt
    // clears the queued marker so it can be queued again, and the message ends in the consumer's error queue.
    [Fact]
    public async Task AnAlwaysFailingEmailSenderLeavesTheInvitationFailedWithTheConfiguredAttemptsAndTheMessageInTheErrorQueue()
    {
        await using var host = NewHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(organizer);
        var (judgeId, email) = Assert.Single(await RegisterAsync(organizer, competitionId, 1));
        await EventualAssert.TrueAsync(() => Task.FromResult(KeycloakOf(host).EnsureCallCount(email) >= 1), "provisioned", Slow);
        EmailOf(host).FailFor(email);
        var queue = await MassTransitDb.ConsumerQueueOfAsync(ConnectionString, SendInvitationEntity);
        var erroredBefore = await ErroredAsync(queue);

        using (var notify = await NotifyAsync(organizer, competitionId))
        {
            Assert.Equal(HttpStatusCode.OK, notify.StatusCode);
        }

        await EventualAssert.EqualAsync(
            erroredBefore + 1, () => ErroredAsync(queue), "message moved to the consumer's error queue", Slow);
        var invitation = await InvitationOfAsync(judgeId);
        Assert.Equal("Failed", invitation.Status);
        Assert.Equal(ConfiguredAttempts, invitation.Attempts);
        Assert.False(string.IsNullOrWhiteSpace(invitation.LastError));
        Assert.Null(invitation.SendQueuedAt);
        Assert.Equal(0, EmailOf(host).SentCount(email));
    }

    /// <summary>Fails the commit of the transaction that carries a new judge, after every statement of the unit of work
    /// (judge, invitation, outbox row) was executed in it.</summary>
    private sealed class FailJudgeCommitInterceptor : DbTransactionInterceptor
    {
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(eventData);
            if (eventData.Context is { } context && context.ChangeTracker.Entries<Judge>().Any())
            {
                throw new InvalidOperationException("Simulated commit failure.");
            }

            return base.TransactionCommittingAsync(transaction, eventData, result, cancellationToken);
        }
    }
}
