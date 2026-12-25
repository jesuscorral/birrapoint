using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BirraPoint.Api.IntegrationTests.Persistence;

/// <summary>
/// The <c>JudgeApplications</c> migration on a database that already holds judges: the Best of Show flag is recalculated
/// for competitions not yet being tasted (FR-226), and two records of one account in a competition, which the new unique
/// index forbids, do not stop it.
/// </summary>
public sealed class JudgeApplicationsBackfillTests : IAsyncLifetime
{
    private const string MigrationSuffix = "_JudgeApplications";

    private readonly TestDatabase _database = new();

    public async ValueTask InitializeAsync() => await _database.StartAsync();

    ValueTask IAsyncDisposable.DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task FlagsAreRecalculatedForDraftAndActiveCompetitionsOnly()
    {
        var connectionString = _database.GetConnectionString();
        await using var organization = await BeforeTheMigrationAsync(connectionString);

        var draft = await CompetitionAsync(connectionString, "Draft");
        var active = await CompetitionAsync(connectionString, "Active");
        var tasting = await CompetitionAsync(connectionString, "InEvaluation");

        await LegacySeed.JudgeAsync(connectionString, draft, "Owner@brew.example");
        await LegacySeed.JudgeAsync(connectionString, active, "collab@brew.example");
        await LegacySeed.JudgeAsync(connectionString, tasting, "owner@brew.example");

        var ownedUnseated = await EntryAsync(connectionString, draft, "owner@brew.example", flagged: false);
        var staleFlag = await EntryAsync(connectionString, draft, "nobody@brew.example", flagged: true);
        var collaborated = await EntryAsync(connectionString, active, "other@brew.example", flagged: false);
        await MessagingDb.ExecuteAsync(
            connectionString,
            "INSERT INTO organization.\"EntryCollaborators\" (\"BeerEntryId\", \"Email\", \"CreatedAt\", \"UpdatedAt\") " +
            "VALUES (@entry, 'collab@brew.example', now(), now())",
            ("entry", collaborated));
        var frozen = await EntryAsync(connectionString, tasting, "owner@brew.example", flagged: false);

        await organization.GetService<IMigrator>().MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(await IsFlaggedAsync(connectionString, ownedUnseated), "an accepted judge's entry, whatever the case of the email");
        Assert.False(await IsFlaggedAsync(connectionString, staleFlag), "no judge owns it");
        Assert.True(await IsFlaggedAsync(connectionString, collaborated), "a collaborator is a co-owner");
        Assert.False(await IsFlaggedAsync(connectionString, frozen), "a competition being tasted keeps its flags");
    }

    [Fact]
    public async Task TwoRecordsOfOneAccountLeaveTheLastLinkedOneWithTheAccount()
    {
        var connectionString = _database.GetConnectionString();
        await using var organization = await BeforeTheMigrationAsync(connectionString);
        var competition = await CompetitionAsync(connectionString, "Draft");
        var older = await LegacySeed.JudgeAsync(connectionString, competition);
        var newer = await LegacySeed.JudgeAsync(connectionString, competition);
        await MessagingDb.ExecuteAsync(
            connectionString,
            "UPDATE organization.\"Judges\" SET \"KeycloakUserId\" = 'kc-same', \"UpdatedAt\" = now() - interval '1 day' WHERE \"Id\" = @id",
            ("id", older));
        await MessagingDb.ExecuteAsync(
            connectionString,
            "UPDATE organization.\"Judges\" SET \"KeycloakUserId\" = 'kc-same' WHERE \"Id\" = @id", ("id", newer));

        await organization.GetService<IMigrator>().MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("kc-same", await AccountAsync(connectionString, newer));
        Assert.Equal(DBNull.Value, await AccountAsync(connectionString, older));
    }

    private static async Task<DbContext> BeforeTheMigrationAsync(string connectionString)
    {
        var context = new OrganizationDbContext(new DbContextOptionsBuilder<OrganizationDbContext>().UseNpgsql(connectionString).Options);
        await LegacySeed.MigrateToBeforeAsync(context, MigrationSuffix);
        return context;
    }

    private static async Task<Guid> CompetitionAsync(string connectionString, string state)
    {
        var id = await LegacySeed.CompetitionAsync(connectionString);
        await MessagingDb.ExecuteAsync(
            connectionString,
            "UPDATE organization.\"Competitions\" SET \"State\" = @state, \"Slug\" = @slug WHERE \"Id\" = @id",
            ("state", state), ("slug", $"legacy-{id:N}"), ("id", id));
        return id;
    }

    private static async Task<Guid> EntryAsync(string connectionString, Guid competitionId, string ownerEmail, bool flagged)
    {
        var participantId = Guid.NewGuid();
        var entryId = Guid.NewGuid();
        await MessagingDb.ExecuteAsync(
            connectionString,
            "INSERT INTO organization.\"Participants\" (\"Id\", \"CompetitionId\", \"Name\", \"Email\", \"CreatedAt\", \"UpdatedAt\") " +
            "VALUES (@id, @competition, 'Brewer', @email, now(), now())",
            ("id", participantId), ("competition", competitionId), ("email", ownerEmail));
        await MessagingDb.ExecuteAsync(
            connectionString,
            "INSERT INTO organization.\"BeerEntries\" (\"Id\", \"CompetitionId\", \"ParticipantId\", \"StyleCode\", \"BlindCode\", " +
            "\"SubmittedAt\", \"AbvPercent\", \"NotValidForBos\", \"CreatedAt\", \"UpdatedAt\") " +
            "VALUES (@id, @competition, @participant, '21A', @code, now(), 5, @flagged, now(), now())",
            ("id", entryId), ("competition", competitionId), ("participant", participantId),
            ("code", entryId.ToString("N")[^6..]), ("flagged", flagged));
        return entryId;
    }

    private static async Task<bool> IsFlaggedAsync(string connectionString, Guid entryId) =>
        (bool)(await MessagingDb.ScalarAsync(
            connectionString, "SELECT \"NotValidForBos\" FROM organization.\"BeerEntries\" WHERE \"Id\" = @id", ("id", entryId)))!;

    private static async Task<object?> AccountAsync(string connectionString, Guid judgeId) =>
        await MessagingDb.ScalarAsync(
            connectionString, "SELECT \"KeycloakUserId\" FROM organization.\"Judges\" WHERE \"Id\" = @id", ("id", judgeId));
}
