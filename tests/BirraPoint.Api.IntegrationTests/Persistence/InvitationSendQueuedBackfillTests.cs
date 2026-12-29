using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.EmailSender;
using BuildingBlocks.Keycloak.Admin;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace BirraPoint.Api.IntegrationTests.Persistence;

/// <summary>
/// The <c>InvitationSendQueuedAt</c> migration of the Organization context adds <c>Invitations.SendQueuedAt</c> and
/// backfills it from the legacy job table while it exists (FR-142, ADR-0047): an invitation whose <c>SendInvitation</c> job is
/// still <c>Pending</c> or <c>Running</c> is marked as queued, so the consumer that takes over the job sends it; invitations
/// with only <c>Completed</c> or <c>Failed</c> jobs, other job types or no job stay untouched. A database without the jobs
/// schema migrates without error. Each test migrates a fresh database up to the migration just before the one under test.
/// </summary>
public sealed class InvitationSendQueuedBackfillTests : IAsyncLifetime
{
    private const string MigrationSuffix = "_InvitationSendQueuedAt";

    private readonly TestDatabase _database = new();

    public async ValueTask InitializeAsync() => await _database.StartAsync();

    ValueTask IAsyncDisposable.DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task OnlyInvitationsWithAPendingOrRunningSendInvitationJobAreMarkedAsQueued()
    {
        var connectionString = await CreateDatabaseAsync();
        await MigrateJobsAsync(connectionString);
        await using var organization = await OrganizationBeforeTheMigrationAsync(connectionString);
        var competitionId = await LegacySeed.CompetitionAsync(connectionString);

        var pending = await LegacySeed.JudgeAsync(connectionString, competitionId);
        var running = await LegacySeed.JudgeAsync(connectionString, competitionId);
        var completed = await LegacySeed.JudgeAsync(connectionString, competitionId);
        var failed = await LegacySeed.JudgeAsync(connectionString, competitionId);
        var otherJobType = await LegacySeed.JudgeAsync(connectionString, competitionId);
        var noJob = await LegacySeed.JudgeAsync(connectionString, competitionId);
        var otherCompetitionId = await LegacySeed.CompetitionAsync(connectionString);
        var otherCompetitionPending = await LegacySeed.JudgeAsync(connectionString, otherCompetitionId);
        await LegacySeed.JobAsync(connectionString, competitionId, "SendInvitation", pending, "Pending");
        await LegacySeed.JobAsync(connectionString, competitionId, "SendInvitation", running, "Running");
        await LegacySeed.JobAsync(connectionString, competitionId, "SendInvitation", completed, "Completed");
        await LegacySeed.JobAsync(connectionString, competitionId, "SendInvitation", failed, "Failed");
        await LegacySeed.JobAsync(connectionString, competitionId, "ProvisionJudgeAccount", otherJobType, "Pending");
        await LegacySeed.JobAsync(connectionString, otherCompetitionId, "SendInvitation", otherCompetitionPending, "Pending");

        await LegacySeed.MigrateToAsync(organization, MigrationSuffix);

        Assert.True(await IsQueuedAsync(connectionString, pending), "a Pending SendInvitation job marks its invitation");
        Assert.True(await IsQueuedAsync(connectionString, running), "a Running SendInvitation job marks its invitation");
        Assert.True(await IsQueuedAsync(connectionString, otherCompetitionPending), "every competition's pending jobs are backfilled");
        Assert.False(await IsQueuedAsync(connectionString, completed), "a Completed job leaves the invitation untouched");
        Assert.False(await IsQueuedAsync(connectionString, failed), "a Failed job leaves the invitation untouched");
        Assert.False(await IsQueuedAsync(connectionString, otherJobType), "only SendInvitation jobs count");
        Assert.False(await IsQueuedAsync(connectionString, noJob), "no job, no marker");
        foreach (var judgeId in new[] { pending, running, completed, failed, otherJobType, noJob })
        {
            Assert.Equal("Pending", await LegacySeed.InvitationStatusAsync(connectionString, judgeId));
        }
    }

    [Fact]
    public async Task TheMigrationSucceedsWhenTheJobsSchemaDoesNotExist()
    {
        var connectionString = await CreateDatabaseAsync();
        await using var organization = await OrganizationBeforeTheMigrationAsync(connectionString);
        var judgeId = await LegacySeed.JudgeAsync(connectionString, await LegacySeed.CompetitionAsync(connectionString));

        await LegacySeed.MigrateToAsync(organization, MigrationSuffix);

        Assert.False(await IsQueuedAsync(connectionString, judgeId));
        Assert.Equal("YES", (string)(await MessagingDb.ScalarAsync(
            connectionString,
            "SELECT is_nullable FROM information_schema.columns " +
            "WHERE table_schema = 'organization' AND table_name = 'Invitations' AND column_name = 'SendQueuedAt'"))!);
    }

    private async Task<string> CreateDatabaseAsync()
    {
        var builder = new NpgsqlConnectionStringBuilder(_database.GetConnectionString())
        {
            Database = $"backfill_{Guid.NewGuid():N}",
        };
        await using var admin = new NpgsqlConnection(_database.GetConnectionString());
        await admin.OpenAsync(TestContext.Current.CancellationToken);
#pragma warning disable CA2100 // Test-generated database name (a Guid), no user input.
        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{builder.Database}\"", admin);
#pragma warning restore CA2100
        await create.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return builder.ConnectionString;
    }

    private static async Task MigrateJobsAsync(string connectionString)
    {
        await using var db = TestDb.Connect(connectionString);
        await LegacyJobs.CreateTableAsync(db.Organization, TestContext.Current.CancellationToken);
    }

    /// <summary>The Organization context migrated up to the migration before <c>InvitationSendQueuedAt</c>; fails clearly
    /// while that migration does not exist.</summary>
    private static async Task<DbContext> OrganizationBeforeTheMigrationAsync(string connectionString)
    {
        var context = new OrganizationDbContext(new DbContextOptionsBuilder<OrganizationDbContext>().UseNpgsql(connectionString).Options);
        try
        {
            await LegacySeed.MigrateToBeforeAsync(context, MigrationSuffix);
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }

        return context;
    }

    private static async Task<bool> IsQueuedAsync(string connectionString, Guid judgeId) =>
        (bool)(await MessagingDb.ScalarAsync(
            connectionString,
            "SELECT \"SendQueuedAt\" IS NOT NULL FROM organization.\"Invitations\" WHERE \"JudgeId\" = @id", ("id", judgeId)))!;
}

/// <summary>Raw SQL for the rows a pre-upgrade database holds, so the tests depend on the stored contract (table and column
/// names of the living data-model) and not on the entity types the upgrade changes.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
    Justification = "Test-only helper: SQL text is fixed, values are always parameters.")]
internal static class LegacySeed
{
    public static async Task MigrateToBeforeAsync(DbContext context, string migrationSuffix)
    {
        var migrations = context.Database.GetMigrations().ToList();
        var index = migrations.FindIndex(m => m.EndsWith(migrationSuffix, StringComparison.Ordinal));
        if (index < 1)
        {
            Assert.Fail($"The Organization context has no '*{migrationSuffix}' migration after InitialCreate (FR-142); migrations: [{string.Join(", ", migrations)}].");
        }

        await context.GetService<IMigrator>().MigrateAsync(migrations[index - 1], TestContext.Current.CancellationToken);
    }

    /// <summary>Up to that migration only: a later one refuses the judges without an account these rows hold.</summary>
    public static Task MigrateToAsync(DbContext context, string migrationSuffix) =>
        context.GetService<IMigrator>().MigrateAsync(
            context.Database.GetMigrations().Single(m => m.EndsWith(migrationSuffix, StringComparison.Ordinal)),
            TestContext.Current.CancellationToken);

    public static async Task<Guid> CompetitionAsync(string connectionString)
    {
        var id = Guid.NewGuid();
        await MessagingDb.ExecuteAsync(
            connectionString,
            "INSERT INTO organization.\"Competitions\" (\"Id\", \"Name\", \"Venue\", \"StartDate\", \"EndDate\", \"State\", \"CreatedByUserId\", \"CreatedAt\", \"UpdatedAt\") " +
            "VALUES (@id, @name, 'Venue', '2026-08-01', '2026-08-03', 'Draft', 'legacy-organizer', now(), now())",
            ("id", id), ("name", $"Legacy {id:N}"));
        return id;
    }

    /// <summary>A judge with a <c>Pending</c> invitation, as registration leaves it.</summary>
    public static async Task<Guid> JudgeAsync(string connectionString, Guid competitionId, string? email = null)
    {
        var id = Guid.NewGuid();
        email ??= $"legacy-{id:N}@brew.example";
        await MessagingDb.ExecuteAsync(
            connectionString,
            "INSERT INTO organization.\"Judges\" (\"Id\", \"CompetitionId\", \"Email\", \"DisplayName\", \"CreatedAt\", \"UpdatedAt\") " +
            "VALUES (@id, @competition, @email, 'Legacy Judge', now(), now())",
            ("id", id), ("competition", competitionId), ("email", email));
        await MessagingDb.ExecuteAsync(
            connectionString,
            "INSERT INTO organization.\"Invitations\" (\"Id\", \"JudgeId\", \"Status\", \"Attempts\", \"CreatedAt\", \"UpdatedAt\") " +
            "VALUES (@id, @judge, 'Pending', 0, now(), now())",
            ("id", Guid.NewGuid()), ("judge", id));
        return id;
    }

    /// <summary>A legacy job row as the old queue wrote it: payload <c>{"JudgeId": ...}</c>, the competition as group key.</summary>
    public static async Task<Guid> JobAsync(string connectionString, Guid competitionId, string type, Guid judgeId, string status)
    {
        var id = Guid.NewGuid();
        await MessagingDb.ExecuteAsync(
            connectionString,
            "INSERT INTO jobs.\"DispatchJobs\" (\"Id\", \"CompetitionId\", \"Type\", \"PayloadJson\", \"Status\", \"Attempts\", \"CreatedAt\", \"UpdatedAt\") " +
            "VALUES (@id, @competition, @type, @payload::jsonb, @status, 0, now(), now())",
            ("id", id), ("competition", competitionId), ("type", type), ("payload", $"{{\"JudgeId\":\"{judgeId}\"}}"), ("status", status));
        return id;
    }

    public static async Task<string> InvitationStatusAsync(string connectionString, Guid judgeId) =>
        (string)(await MessagingDb.ScalarAsync(
            connectionString, "SELECT \"Status\" FROM organization.\"Invitations\" WHERE \"JudgeId\" = @id", ("id", judgeId)))!;
}
