using System.Globalization;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Common.Domain;
using BirraPoint.Contracts.Organization;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

/// <summary>
/// Cutover without loss (R-108-7): a message committed to a module's old outbox before the upgrade is still delivered by
/// the old dispatcher, which stays registered for draining, and reaches the same reaction as a MassTransit message
/// (FR-128). Rows are seeded straight into <c>organization."OutboxMessages"</c> and <c>judging."OutboxMessages"</c>
/// exactly as the previous version stored them.
/// </summary>
public sealed class LegacyDrainTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private static readonly TimeSpan Reaction = TimeSpan.FromSeconds(20);

    private async Task<Guid> SeedLegacyRowAsync(string schema, string type, string payloadJson)
    {
        var id = Guid.NewGuid();
        await MessagingDb.ExecuteAsync(
            ConnectionString,
            $"INSERT INTO {schema}.\"OutboxMessages\" (\"Id\", \"Type\", \"Version\", \"PayloadJson\", \"OccurredAt\", \"Status\", \"Attempts\") " +
            "VALUES (@id, @type, 1, @payload::jsonb, now(), 'Pending', 0)",
            ("id", id), ("type", type), ("payload", payloadJson));
        return id;
    }

    private static string Json(string name, Guid value) => string.Create(CultureInfo.InvariantCulture, $"\"{name}\":\"{value}\"");

    [Fact]
    public async Task ALegacyCompetitionFinalizedRowIsDeliveredToPublicationByTheOldDispatcher()
    {
        await using var host = NewHost();
        using var organizer = OrganizerClient(host, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(organizer, "LegacyFinalized");

        var rowId = await SeedLegacyRowAsync(MessagingDb.Organization, MessagingDb.CompetitionFinalized, $"{{{Json("competitionId", competitionId)}}}");

        await MessagingDb.AwaitDeliveredAsync(ConnectionString, MessagingDb.Organization, rowId);
        await EventualAssert.EqualAsync(
            1L, () => MessagingDb.JobCountAsync(ConnectionString, competitionId, DispatchJobType.GeneratePdfs),
            "one GeneratePdfs job staged by Publication", Reaction);
        Assert.Equal(1, await MessagingDb.InboxCountAsync(ConnectionString, MessagingDb.Publication, rowId));
    }

    [Fact]
    public async Task ALegacyEvaluationCorrectedRowStagesTheRefreshJob()
    {
        await using var host = NewHost();
        using var organizer = OrganizerClient(host, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(organizer, "LegacyCorrected");
        await SeedCompetitionStateAsync(host.Services, competitionId, CompetitionState.Finalized);

        var rowId = await SeedLegacyRowAsync(
            MessagingDb.Judging, MessagingDb.EvaluationCorrected,
            $"{{{Json("competitionId", competitionId)},{Json("beerEntryId", Guid.NewGuid())},{Json("evaluationId", Guid.NewGuid())}}}");

        await MessagingDb.AwaitDeliveredAsync(ConnectionString, MessagingDb.Judging, rowId);
        await EventualAssert.EqualAsync(
            1L, () => MessagingDb.JobCountAsync(ConnectionString, competitionId, DispatchJobType.RefreshResults),
            "one RefreshResults job staged by Publication", Reaction);
    }

    [Fact]
    public async Task ALegacyTableJudgesChangedRowRecomputesTheFlagsInOrganization()
    {
        await using var host = NewHost();
        using var organizer = OrganizerClient(host, NewOrganizerSub());
        var services = host.Services;
        var competitionId = await CreateCompetitionAsync(organizer, "LegacyTable");
        var ownerEmail = NewEmail("legacy-owner");
        var participantId = await SeedParticipantAsync(services, competitionId, "Legacy Brewer", ownerEmail);
        var ownedEntryId = await SeedEntryAsync(services, competitionId, participantId, "Legacy Brew");
        var judgeId = await SeedJudgeAsync(services, competitionId, ownerEmail);
        var tableId = await SeedTableAsync(services, competitionId, "Legacy table");
        await SeedTableSeatAsync(services, tableId, judgeId);

        var rowId = await SeedLegacyRowAsync(
            MessagingDb.Judging, MessagingDb.TableJudgesChanged,
            $"{{{Json("competitionId", competitionId)},{Json("tableId", tableId)},\"addedJudgeIds\":[\"{judgeId}\"],\"removedJudgeIds\":[]}}");

        await MessagingDb.AwaitDeliveredAsync(ConnectionString, MessagingDb.Judging, rowId);
        await EventualAssert.EqualAsync(
            true, () => IsNotValidForBosAsync(services, ownedEntryId), "the owner's entry is flagged", Reaction);
        Assert.Equal(1, await MessagingDb.InboxCountAsync(ConnectionString, MessagingDb.Organization, rowId));
    }

    [Fact]
    public async Task ALegacyJudgeEmailChangedRowIsDeliveredToJudging()
    {
        await using var host = NewHost();
        using var organizer = OrganizerClient(host, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(organizer, "LegacyEmail");
        var judgeId = await SeedJudgeAsync(host.Services, competitionId, NewEmail("legacy-judge"));

        var rowId = await SeedLegacyRowAsync(
            MessagingDb.Organization, MessagingDb.JudgeEmailChanged, $"{{{Json("competitionId", competitionId)},{Json("judgeId", judgeId)}}}");

        await MessagingDb.AwaitDeliveredAsync(ConnectionString, MessagingDb.Organization, rowId);
        Assert.Equal(1, await MessagingDb.InboxCountAsync(ConnectionString, MessagingDb.Judging, rowId));
    }
}
