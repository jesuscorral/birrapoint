using System.Net;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Contracts.Organization.IntegrationEvents;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

/// <summary>
/// A judge's email correction re-applies the conflict rules against the new address (FR-082, US20): flags are
/// recomputed in the response transaction, <c>organization.judge-email-changed</c> is stored with them through the
/// shared outbox, and Judging alerts the organizers with <c>JudgeConflictDetected</c> after its own commit (FR-084)
/// when the judge sits at a table holding an entry they now own. The judge stays seated.
/// </summary>
public sealed class JudgeEmailChangedFlowTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private const string Entity = "organization.judge-email-changed";
    private static readonly TimeSpan AlertTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Absence is proven after the reaction committed; this is the grace for a push that would follow it.</summary>
    private static readonly TimeSpan NoAlertWindow = TimeSpan.FromSeconds(1.5);

    private sealed record Scenario(
        string OrganizerSub, Guid CompetitionId, Guid JudgeId, string JudgeDisplayName, string OldEmail,
        Guid TableId, Guid TableEntryId, string TableEntryOwnerEmail);

    /// <summary>Draft competition; judge J (never logged in) seated at a table whose only sample belongs to
    /// another brewer. J's old address owns nothing yet.</summary>
    private static async Task<Scenario> SeedScenarioAsync(WebApplicationFactory<Program> host, HttpClient organizer, string organizerSub)
    {
        var services = host.Services;
        var competitionId = await CreateCompetitionAsync(organizer);
        var oldEmail = NewEmail("judge-old");
        var judgeId = await SeedJudgeAsync(services, competitionId, oldEmail);
        var tableEntryOwnerEmail = NewEmail("table-owner");
        var participantId = await SeedParticipantAsync(services, competitionId, "Secret Table Brewer", tableEntryOwnerEmail);
        var tableEntryId = await SeedEntryAsync(services, competitionId, participantId, "Secret Table Brew");
        var tableId = await SeedTableAsync(services, competitionId, "Table A");
        await SeedTableSeatAsync(services, tableId, judgeId);
        await SeedTableSampleAsync(services, tableId, tableEntryId);
        return new Scenario(
            organizerSub, competitionId, judgeId, oldEmail.Split('@')[0], oldEmail, tableId, tableEntryId, tableEntryOwnerEmail);
    }

    private static async Task<HubTestClient> OrganizerHubAsync(WebApplicationFactory<Program> host, Scenario s)
    {
        var hub = await HubTestClient.ConnectAsync(host.Server, TestJwtIssuer.IssueToken(s.OrganizerSub, null, "ORGANIZER"));
        await hub.InvokeAsync("JoinCompetitionAsOrganizer", s.CompetitionId);
        return hub;
    }

    [Fact]
    public async Task ACorrectedEmailThatNowOwnsAnEntryAtTheJudgesTableFlagsItAtOnceAndAlertsOrganizersExactlyOnce()
    {
        await using var host = NewMessagingHost();
        var organizerSub = NewOrganizerSub();
        using var organizer = OrganizerClient(host.Factory, organizerSub);
        var s = await SeedScenarioAsync(host.Factory, organizer, organizerSub);
        await using var hub = await OrganizerHubAsync(host.Factory, s);

        var response = await UpdateJudgeEmailAsync(organizer, s.CompetitionId, s.JudgeId, s.TableEntryOwnerEmail);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // Recomputed by Organization in the response transaction: no waiting.
        Assert.True(await IsNotValidForBosAsync(host.Services, s.TableEntryId));

        var alert = await hub.NextAsync("JudgeConflictDetected", AlertTimeout);
        Assert.NotNull(alert);
        Assert.Equal(s.TableId, alert.Value.GetProperty("tableId").GetGuid());
        Assert.Equal(s.JudgeId, alert.Value.GetProperty("judgeId").GetGuid());
        Assert.Equal(s.JudgeDisplayName, alert.Value.GetProperty("judgeDisplayName").GetString());
        Assert.Equal([s.TableEntryId], alert.Value.GetProperty("beerEntryIds").EnumerateArray().Select(e => e.GetGuid()));

        Assert.True(await IsSeatedAsync(host.Services, s.TableId, s.JudgeId));
        Assert.Null(await hub.NextAsync("JudgeConflictDetected", NoAlertWindow));
    }

    [Fact]
    public async Task TheSameMessageIdDeliveredThreeTimesSendsOneAlert()
    {
        await using var host = NewMessagingHost();
        var organizerSub = NewOrganizerSub();
        using var organizer = OrganizerClient(host.Factory, organizerSub);
        var s = await SeedScenarioAsync(host.Factory, organizer, organizerSub);
        await using var hub = await OrganizerHubAsync(host.Factory, s);
        Assert.Equal(HttpStatusCode.OK, (await UpdateJudgeEmailAsync(organizer, s.CompetitionId, s.JudgeId, s.TableEntryOwnerEmail)).StatusCode);
        Assert.NotNull(await hub.NextAsync("JudgeConflictDetected", AlertTimeout)); // the alert of the committed correction
        var messageId = Guid.NewGuid();

        for (var delivery = 0; delivery < 3; delivery++)
        {
            await PublishWithIdAsync(host.Services, new JudgeEmailChanged(s.CompetitionId, s.JudgeId), messageId);
        }

        // The first delivery of a new MessageId reacts again; the two repeats do not.
        Assert.NotNull(await hub.NextAsync("JudgeConflictDetected", AlertTimeout));
        await AwaitConsumedAsync(messageId);
        Assert.Null(await hub.NextAsync("JudgeConflictDetected", NoAlertWindow));
        Assert.Equal(1, await MassTransitDb.ConsumedCountAsync(ConnectionString, messageId));
    }

    [Fact]
    public async Task ARestartBetweenCommitAndDeliveryStillDeliversTheMessage()
    {
        Guid messageId;
        Guid competitionId;
        await using (var held = NewMessagingHost(holdOutbox: true))
        {
            var organizerSub = NewOrganizerSub();
            using var organizer = OrganizerClient(held.Factory, organizerSub);
            var s = await SeedScenarioAsync(held.Factory, organizer, organizerSub);
            competitionId = s.CompetitionId;

            Assert.Equal(HttpStatusCode.OK, (await UpdateJudgeEmailAsync(organizer, s.CompetitionId, s.JudgeId, s.TableEntryOwnerEmail)).StatusCode);

            Assert.Equal(1, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, competitionId));
            messageId = await MassTransitDb.OutboxMessageIdAsync(ConnectionString, Entity, competitionId);
            Assert.Equal(0, await MassTransitDb.ConsumedCountAsync(ConnectionString, messageId));
        }

        await using var running = NewMessagingHost();
        _ = running.Services;

        await EventualAssert.EqualAsync(
            1L, () => MassTransitDb.ConsumedCountAsync(ConnectionString, messageId), "message consumed by Judging", AlertTimeout);
        await EventualAssert.EqualAsync(
            0L, () => MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, competitionId), "outbox row delivered and removed", AlertTimeout);
    }

    [Fact]
    public async Task ACorrectionThatDoesNotCommitLeavesNoMessageAndNoFlagAndALaterOneStoresExactlyOne()
    {
        await using var held = NewMessagingHost(holdOutbox: true);
        var organizerSub = NewOrganizerSub();
        using var organizer = OrganizerClient(held.Factory, organizerSub);
        var s = await SeedScenarioAsync(held.Factory, organizer, organizerSub);

        held.Failure.Arm();
        var failed = await UpdateJudgeEmailAsync(organizer, s.CompetitionId, s.JudgeId, s.TableEntryOwnerEmail);
        held.Failure.Disarm();

        Assert.False(failed.IsSuccessStatusCode);
        Assert.Equal(0, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, s.CompetitionId));
        Assert.False(await IsNotValidForBosAsync(held.Services, s.TableEntryId));

        Assert.Equal(HttpStatusCode.OK, (await UpdateJudgeEmailAsync(organizer, s.CompetitionId, s.JudgeId, s.TableEntryOwnerEmail)).StatusCode);
        Assert.Equal(1, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, s.CompetitionId));
    }

    [Fact]
    public async Task ACorrectedEmailOwningAnEntryElsewhereFlagsItButSendsNoAlert()
    {
        await using var host = NewMessagingHost();
        var organizerSub = NewOrganizerSub();
        using var organizer = OrganizerClient(host.Factory, organizerSub);
        var s = await SeedScenarioAsync(host.Factory, organizer, organizerSub);
        var newEmail = NewEmail("judge-new");
        var participantId = await SeedParticipantAsync(host.Services, s.CompetitionId, "Elsewhere Brewer", newEmail);
        var elsewhereEntryId = await SeedEntryAsync(host.Services, s.CompetitionId, participantId, "Elsewhere Brew");
        await using var hub = await OrganizerHubAsync(host.Factory, s);

        var response = await UpdateJudgeEmailAsync(organizer, s.CompetitionId, s.JudgeId, newEmail);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(await IsNotValidForBosAsync(host.Services, elsewhereEntryId));
        Assert.Null(await hub.NextAsync("JudgeConflictDetected", NoAlertWindow));
        Assert.True(await IsSeatedAsync(host.Services, s.TableId, s.JudgeId));
    }

    [Fact]
    public async Task TheOldAddressFlagClearsInTheSameResponseWhenNoCoOwnerIsEngaged()
    {
        await using var host = NewMessagingHost();
        var organizerSub = NewOrganizerSub();
        using var organizer = OrganizerClient(host.Factory, organizerSub);
        var s = await SeedScenarioAsync(host.Factory, organizer, organizerSub);
        var participantId = await SeedParticipantAsync(host.Services, s.CompetitionId, "Old Address Brewer", s.OldEmail);
        var oldOwnedEntryId = await SeedEntryAsync(host.Services, s.CompetitionId, participantId, "Old Address Brew");
        await MessagingDb.ExecuteAsync(
            ConnectionString, "UPDATE organization.\"BeerEntries\" SET \"NotValidForBos\" = true WHERE \"Id\" = @id", ("id", oldOwnedEntryId));
        await using var hub = await OrganizerHubAsync(host.Factory, s);

        var response = await UpdateJudgeEmailAsync(organizer, s.CompetitionId, s.JudgeId, NewEmail("judge-new"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(await IsNotValidForBosAsync(host.Services, oldOwnedEntryId));
        Assert.Null(await hub.NextAsync("JudgeConflictDetected", NoAlertWindow));
    }
}
