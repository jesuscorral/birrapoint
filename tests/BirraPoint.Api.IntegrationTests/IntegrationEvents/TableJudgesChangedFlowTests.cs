using System.Net;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Contracts.Judging.IntegrationEvents;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

/// <summary>
/// Table edits travel as <c>judging.table-judges-changed</c> through the shared outbox and Organization recomputes the
/// Best of Show flags from current engagement when it receives them (FR-018, FR-124, FR-125, SC-040): same result
/// whatever the delivery order, a repeated <c>MessageId</c> has no effect and a rolled back edit sends nothing.
/// </summary>
public sealed class TableJudgesChangedFlowTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private const string Entity = "judging.table-judges-changed";
    private static readonly TimeSpan Reaction = TimeSpan.FromSeconds(15);

    private sealed record Scenario(
        Guid CompetitionId, Guid TableId, string TableName, Guid OwnerJudgeId, Guid BystanderJudgeId,
        Guid OwnedEntryId, Guid SampleEntryId, string OwnerEmail);

    /// <summary>A Draft competition, a table with a bystander judge and one unrelated sample, and a judge
    /// (not yet seated) who owns another entry.</summary>
    private static async Task<Scenario> SeedScenarioAsync(WebApplicationFactory<Program> host, HttpClient organizer)
    {
        var services = host.Services;
        var competitionId = await CreateCompetitionAsync(organizer);
        var ownerEmail = NewEmail("judge-owner");
        var ownerParticipantId = await SeedParticipantAsync(services, competitionId, "Judge Brewer", ownerEmail);
        var ownedEntryId = await SeedEntryAsync(services, competitionId, ownerParticipantId, "Judge's Own Brew");
        var otherParticipantId = await SeedParticipantAsync(services, competitionId, "Other Brewer", NewEmail("other"));
        var sampleEntryId = await SeedEntryAsync(services, competitionId, otherParticipantId, "Unrelated Brew");
        var ownerJudgeId = await SeedJudgeAsync(services, competitionId, ownerEmail);
        var bystanderJudgeId = await SeedJudgeAsync(services, competitionId, NewEmail("bystander"));

        var tableName = $"Table {Guid.NewGuid():N}";
        var tableId = await ReadIdAsync(await CreateTableAsync(organizer, competitionId, tableName, [bystanderJudgeId], [sampleEntryId]));
        return new Scenario(competitionId, tableId, tableName, ownerJudgeId, bystanderJudgeId, ownedEntryId, sampleEntryId, ownerEmail);
    }

    private static Task AwaitFlagAsync(IServiceProvider services, Guid entryId, bool expected) =>
        EventualAssert.EqualAsync(
            expected, () => IsNotValidForBosAsync(services, entryId), $"NotValidForBos of {entryId} becomes {expected}", Reaction);

    private static Task<HttpResponseMessage> AddOwnerAsync(HttpClient organizer, Scenario s) =>
        UpdateTableAsync(organizer, s.CompetitionId, s.TableId, s.TableName, [s.BystanderJudgeId, s.OwnerJudgeId], [s.SampleEntryId]);

    private static Task<HttpResponseMessage> RemoveOwnerAsync(HttpClient organizer, Scenario s) =>
        UpdateTableAsync(organizer, s.CompetitionId, s.TableId, s.TableName, [s.BystanderJudgeId], [s.SampleEntryId]);

    [Fact]
    public async Task AddingAJudgeWhoOwnsAnEntryFlagsItOnceTheMessageIsDelivered()
    {
        await using var host = NewMessagingHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var s = await SeedScenarioAsync(host.Factory, organizer);

        var response = await AddOwnerAsync(organizer, s);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // The response still reports the flagged entries at once; only the persisted flag is eventual.
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Contains(s.OwnedEntryId, body.RootElement.GetProperty("bosFlaggedEntryIds").EnumerateArray().Select(e => e.GetGuid()));
        await AwaitFlagAsync(host.Services, s.OwnedEntryId, expected: true);
        Assert.False(await IsNotValidForBosAsync(host.Services, s.SampleEntryId));
    }

    [Fact]
    public async Task RemovingTheJudgeClearsTheFlagWhenNoCoOwnerIsEngaged()
    {
        await using var host = NewMessagingHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var s = await SeedScenarioAsync(host.Factory, organizer);
        await AddOwnerAsync(organizer, s);
        await AwaitFlagAsync(host.Services, s.OwnedEntryId, expected: true);

        var response = await RemoveOwnerAsync(organizer, s);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await AwaitFlagAsync(host.Services, s.OwnedEntryId, expected: false);
    }

    [Fact]
    public async Task RemovingTheJudgeKeepsTheFlagWhileACoOwnerStaysEngaged()
    {
        Guid removalMessageId;
        Guid sharedEntryId;
        Scenario s;

        // Stage the removal in the outbox, then let a restarted host deliver it, so "nothing changed" is read after the
        // reaction ran (it is known to have been consumed).
        await using (var held = NewMessagingHost(holdOutbox: true))
        {
            using var organizer = OrganizerClient(held.Factory, NewOrganizerSub());
            s = await SeedScenarioAsync(held.Factory, organizer);
            var services = held.Services;

            // A collaborator of the same entry, seated at a second table; the owner is seated at the first one.
            var collaboratorEmail = NewEmail("collaborator");
            var collaboratorJudgeId = await SeedJudgeAsync(services, s.CompetitionId, collaboratorEmail);
            var sharedParticipantId = await SeedParticipantAsync(services, s.CompetitionId, "Shared Brewer", NewEmail("shared"));
            sharedEntryId = await SeedEntryAsync(
                services, s.CompetitionId, sharedParticipantId, "Shared Brew", collaboratorEmails: [s.OwnerEmail, collaboratorEmail]);
            var table2EntryId = await SeedEntryAsync(services, s.CompetitionId, sharedParticipantId, "Table 2 Brew");
            await ReadIdAsync(await CreateTableAsync(
                organizer, s.CompetitionId, $"Table2 {Guid.NewGuid():N}", [collaboratorJudgeId], [table2EntryId]));
            await AddOwnerAsync(organizer, s);
            Assert.Equal(HttpStatusCode.OK, (await RemoveOwnerAsync(organizer, s)).StatusCode);
            await MessagingDb.ExecuteAsync(
                ConnectionString, "UPDATE organization.\"BeerEntries\" SET \"NotValidForBos\" = true WHERE \"Id\" = @id", ("id", sharedEntryId));

            Assert.True(await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, s.CompetitionId) >= 3);
            removalMessageId = await LastMessageIdAsync(s.CompetitionId);
        }

        await using var running = NewMessagingHost();
        _ = running.Services;
        await EventualAssert.EqualAsync(
            1L, () => MassTransitDb.ConsumedCountAsync(ConnectionString, removalMessageId), "removal consumed by Organization", Reaction);
        await EventualAssert.EqualAsync(
            0L, () => MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, s.CompetitionId), "every message delivered", Reaction);

        Assert.True(await IsNotValidForBosAsync(running.Services, sharedEntryId));
        Assert.False(await IsNotValidForBosAsync(running.Services, s.SampleEntryId));
    }

    [Fact]
    public async Task TheAdditionAndRemovalMessagesInReverseOrderConvergeToTheFlagsOfTheFinalState()
    {
        await using var host = NewMessagingHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var s = await SeedScenarioAsync(host.Factory, organizer);
        // The judge ends up seated, as an earlier delivered edit would have left it; no flag yet.
        await SeedTableSeatAsync(host.Services, s.TableId, s.OwnerJudgeId);
        var older = Guid.NewGuid();
        var newer = Guid.NewGuid();

        // The newer message (the judge was added back) arrives before the older one (the judge was removed).
        await PublishWithIdAsync(host.Services, new TableJudgesChanged(s.CompetitionId, s.TableId, [s.OwnerJudgeId], []), newer);
        await PublishWithIdAsync(host.Services, new TableJudgesChanged(s.CompetitionId, s.TableId, [], [s.OwnerJudgeId]), older);

        await AwaitFlagAsync(host.Services, s.OwnedEntryId, expected: true);
        await AwaitConsumedAsync(older);
        await AwaitConsumedAsync(newer);
        Assert.True(await IsNotValidForBosAsync(host.Services, s.OwnedEntryId));
    }

    [Fact]
    public async Task TheSameMessageIdDeliveredThreeTimesHasOneEffect()
    {
        await using var host = NewMessagingHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var s = await SeedScenarioAsync(host.Factory, organizer);
        await AddOwnerAsync(organizer, s);
        await AwaitFlagAsync(host.Services, s.OwnedEntryId, expected: true);

        // Un-flag behind the module's back: only a reaction that runs again could set it back.
        await MessagingDb.ExecuteAsync(
            ConnectionString, "UPDATE organization.\"BeerEntries\" SET \"NotValidForBos\" = false WHERE \"Id\" = @id", ("id", s.OwnedEntryId));
        var messageId = Guid.NewGuid();
        var message = new TableJudgesChanged(s.CompetitionId, s.TableId, [s.OwnerJudgeId], []);

        await PublishWithIdAsync(host.Services, message, messageId);
        await AwaitFlagAsync(host.Services, s.OwnedEntryId, expected: true);
        await AwaitConsumedAsync(messageId);
        await MessagingDb.ExecuteAsync(
            ConnectionString, "UPDATE organization.\"BeerEntries\" SET \"NotValidForBos\" = false WHERE \"Id\" = @id", ("id", s.OwnedEntryId));

        await PublishWithIdAsync(host.Services, message, messageId);
        await PublishWithIdAsync(host.Services, message, messageId);
        await AwaitConsumedAsync(messageId);

        Assert.False(await IsNotValidForBosAsync(host.Services, s.OwnedEntryId));
        Assert.Equal(1, await MassTransitDb.ConsumedCountAsync(ConnectionString, messageId));
    }

    [Fact]
    public async Task ATableEditThatDoesNotCommitStoresNoMessageAndALaterOneStoresExactlyOne()
    {
        await using var held = NewMessagingHost(holdOutbox: true);
        using var organizer = OrganizerClient(held.Factory, NewOrganizerSub());
        var s = await SeedScenarioAsync(held.Factory, organizer);
        var before = await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, s.CompetitionId);

        held.Failure.Arm();
        var failed = await AddOwnerAsync(organizer, s);
        held.Failure.Disarm();

        Assert.False(failed.IsSuccessStatusCode);
        Assert.Equal(before, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, s.CompetitionId));
        Assert.False(await IsNotValidForBosAsync(held.Services, s.OwnedEntryId));

        Assert.Equal(HttpStatusCode.OK, (await AddOwnerAsync(organizer, s)).StatusCode);
        Assert.Equal(before + 1, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, s.CompetitionId));
    }

    [Fact]
    public async Task ARestartBetweenCommitAndDeliveryStillFlagsTheEntry()
    {
        Scenario s;
        Guid messageId;
        await using (var held = NewMessagingHost(holdOutbox: true))
        {
            using var organizer = OrganizerClient(held.Factory, NewOrganizerSub());
            s = await SeedScenarioAsync(held.Factory, organizer);
            var before = await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, s.CompetitionId);

            Assert.Equal(HttpStatusCode.OK, (await AddOwnerAsync(organizer, s)).StatusCode);

            Assert.Equal(before + 1, await MassTransitDb.OutboxRowCountAsync(ConnectionString, Entity, s.CompetitionId));
            messageId = await LastMessageIdAsync(s.CompetitionId);
            Assert.False(await IsNotValidForBosAsync(held.Services, s.OwnedEntryId));
        }

        await using var running = NewMessagingHost();
        _ = running.Services;

        await AwaitFlagAsync(running.Services, s.OwnedEntryId, expected: true);
        await EventualAssert.EqualAsync(
            1L, () => MassTransitDb.ConsumedCountAsync(ConnectionString, messageId), "message consumed once", Reaction);
    }

    private async Task<Guid> LastMessageIdAsync(Guid competitionId) =>
        (Guid)(await MessagingDb.ScalarAsync(
            ConnectionString,
            "SELECT \"MessageId\" FROM messaging.\"OutboxMessage\" WHERE \"MessageType\" ILIKE @type AND \"Body\" ILIKE @body " +
            "ORDER BY \"SequenceNumber\" DESC LIMIT 1",
            ("type", $"%{Entity}%"), ("body", $"%{competitionId}%")))!;
}
