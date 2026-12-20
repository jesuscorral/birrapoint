using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.Modules.Publication.Dispatch;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Publication.Domain;
using BirraPoint.Publication.Persistence;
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
/// The <c>ResultsPipelineAndDeliveries</c> migration of the Publication context creates <c>ResultsPipelines</c> and
/// <c>ResultEmailDeliveries</c> and backfills them from the legacy job table while it exists (FR-142, R-151-6, ADR-0047): one
/// delivery per <c>SendResultEmail</c> job with status, attempts and last error copied (<c>Running</c> as <c>Pending</c>), one
/// pipeline row per competition with a <c>GeneratePdfs</c> job whose stage statuses come from the latest <c>GeneratePdfs</c> and
/// <c>BundleZip</c> job (<c>Pending</c> when absent); competitions without those jobs get nothing. A database without the jobs
/// schema migrates without error. Each test migrates a fresh database up to the migration just before the one under test.
/// </summary>
public sealed class DispatchHistoryBackfillTests : IAsyncLifetime
{
    private const string MigrationSuffix = "_ResultsPipelineAndDeliveries";

    private readonly TestDatabase _database = new();

    public async ValueTask InitializeAsync() => await _database.StartAsync();

    ValueTask IAsyncDisposable.DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task JobRowsBecomeDeliveriesAndPipelineRowsWithTheirStatusesAttemptsAndErrors()
    {
        var connectionString = await CreateDatabaseAsync();
        await using (var db = TestDb.Connect(connectionString))
        {
            await LegacyJobs.CreateTableAsync(db.Publication, TestContext.Current.CancellationToken);
        }

        await using var publication = await PublicationBeforeTheMigrationAsync(connectionString);

        // A: the newest GeneratePdfs job wins over an older failed one; every email job becomes a delivery.
        var finished = Guid.NewGuid();
        await LegacyJobs.InsertAsync(connectionString, finished, "GeneratePdfs", "Failed", ago: 10);
        await LegacyJobs.InsertAsync(connectionString, finished, "GeneratePdfs", "Completed", ago: 1);
        await LegacyJobs.InsertAsync(connectionString, finished, "BundleZip", "Completed", ago: 1);
        var completed = Guid.NewGuid();
        var failed = Guid.NewGuid();
        var running = Guid.NewGuid();
        var pending = Guid.NewGuid();
        await LegacyJobs.InsertEmailAsync(connectionString, finished, completed, "Completed", attempts: 1);
        await LegacyJobs.InsertEmailAsync(connectionString, finished, failed, "Failed", attempts: 5, lastError: "SMTP down");
        await LegacyJobs.InsertEmailAsync(connectionString, finished, running, "Running", attempts: 2, lastError: "earlier failure");
        await LegacyJobs.InsertEmailAsync(connectionString, finished, pending, "Pending", attempts: 0);
        // B..D: stage statuses from the latest job of each stage, Pending when the stage has no job.
        var onlySheets = Guid.NewGuid();
        await LegacyJobs.InsertAsync(connectionString, onlySheets, "GeneratePdfs", "Pending", ago: 1);
        var archivePending = Guid.NewGuid();
        await LegacyJobs.InsertAsync(connectionString, archivePending, "GeneratePdfs", "Completed", ago: 2);
        await LegacyJobs.InsertAsync(connectionString, archivePending, "BundleZip", "Pending", ago: 1);
        var archiveFailed = Guid.NewGuid();
        await LegacyJobs.InsertAsync(connectionString, archiveFailed, "GeneratePdfs", "Completed", ago: 2);
        await LegacyJobs.InsertAsync(connectionString, archiveFailed, "BundleZip", "Failed", ago: 1);
        // E: other job types never create pipeline or delivery rows.
        var unrelated = Guid.NewGuid();
        await LegacyJobs.InsertAsync(connectionString, unrelated, "SendInvitation", "Pending", ago: 1);
        await LegacyJobs.InsertAsync(connectionString, unrelated, "RefreshResults", "Completed", ago: 1);

        await publication.GetService<IMigrator>().MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);

        var pipelineOfFinished = Expect.NotNull(await DispatchDb.PipelineAsync(connectionString, finished));
        Assert.Equal("Completed", pipelineOfFinished.SheetsStatus);
        Assert.Equal("Completed", pipelineOfFinished.ArchiveStatus);
        Assert.Empty(pipelineOfFinished.PendingRefreshEntryIds);
        var deliveries = await DispatchDb.DeliveriesAsync(connectionString, finished);
        Assert.Equal(4, deliveries.Count);
        Assert.Equal(("Completed", 1, (string?)null), Summary(deliveries, completed));
        Assert.Equal(("Failed", 5, "SMTP down"), Summary(deliveries, failed));
        Assert.Equal(("Pending", 2, "earlier failure"), Summary(deliveries, running));
        Assert.Equal(("Pending", 0, (string?)null), Summary(deliveries, pending));

        var sheetsOnly = Expect.NotNull(await DispatchDb.PipelineAsync(connectionString, onlySheets));
        Assert.Equal(("Pending", "Pending"), (sheetsOnly.SheetsStatus, sheetsOnly.ArchiveStatus));
        var archiveNotBuilt = Expect.NotNull(await DispatchDb.PipelineAsync(connectionString, archivePending));
        Assert.Equal(("Completed", "Pending"), (archiveNotBuilt.SheetsStatus, archiveNotBuilt.ArchiveStatus));
        var archiveBroken = Expect.NotNull(await DispatchDb.PipelineAsync(connectionString, archiveFailed));
        Assert.Equal(("Completed", "Failed"), (archiveBroken.SheetsStatus, archiveBroken.ArchiveStatus));

        Assert.Null(await DispatchDb.PipelineAsync(connectionString, unrelated));
        Assert.Empty(await DispatchDb.DeliveriesAsync(connectionString, unrelated));
    }

    [Fact]
    public async Task TheMigrationSucceedsWhenTheJobsSchemaDoesNotExist()
    {
        var connectionString = await CreateDatabaseAsync();
        await using var publication = await PublicationBeforeTheMigrationAsync(connectionString);

        await publication.GetService<IMigrator>().MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(0, await MessagingDb.CountAsync(connectionString, "SELECT count(*) FROM publication.\"ResultsPipelines\""));
        Assert.Equal(0, await MessagingDb.CountAsync(connectionString, "SELECT count(*) FROM publication.\"ResultEmailDeliveries\""));

        // A pipeline row written without a pending list starts with an empty one (data-model §ResultsPipeline default).
        var competitionId = Guid.NewGuid();
        await MessagingDb.ExecuteAsync(
            connectionString,
            "INSERT INTO publication.\"ResultsPipelines\" (\"CompetitionId\", \"SheetsStatus\", \"ArchiveStatus\", \"CreatedAt\", \"UpdatedAt\") " +
            "VALUES (@id, 'Pending', 'Pending', now(), now())",
            ("id", competitionId));
        Assert.Empty(Expect.NotNull(await DispatchDb.PipelineAsync(connectionString, competitionId)).PendingRefreshEntryIds);
    }

    [Fact]
    public async Task TheDeliveryOfAParticipantIsUniquePerCompetition()
    {
        var connectionString = await CreateDatabaseAsync();
        await using var publication = await PublicationBeforeTheMigrationAsync(connectionString);
        await publication.GetService<IMigrator>().MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);
        var competitionId = Guid.NewGuid();
        var participantId = Guid.NewGuid();
        await DispatchDb.SeedDeliveryAsync(connectionString, competitionId, participantId, "Pending");

        var duplicate = await Assert.ThrowsAsync<PostgresException>(
            () => DispatchDb.SeedDeliveryAsync(connectionString, competitionId, participantId, "Pending"));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);
        await DispatchDb.SeedDeliveryAsync(connectionString, Guid.NewGuid(), participantId, "Pending");
    }

    private static (string Status, int Attempts, string? LastError) Summary(IReadOnlyList<DeliveryRow> rows, Guid participantId)
    {
        var row = rows.Single(r => r.ParticipantId == participantId);
        return (row.Status, row.Attempts, row.LastError);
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

    /// <summary>The Publication context migrated up to the migration before <c>ResultsPipelineAndDeliveries</c>; fails clearly
    /// while that migration does not exist.</summary>
    private static async Task<DbContext> PublicationBeforeTheMigrationAsync(string connectionString)
    {
        var context = new PublicationDbContext(new DbContextOptionsBuilder<PublicationDbContext>().UseNpgsql(connectionString).Options);
        try
        {
            var migrations = context.Database.GetMigrations().ToList();
            var index = migrations.FindIndex(m => m.EndsWith(MigrationSuffix, StringComparison.Ordinal));
            if (index < 1)
            {
                Assert.Fail($"The Publication context has no '*{MigrationSuffix}' migration after InitialCreate (FR-142); migrations: [{string.Join(", ", migrations)}].");
            }

            await context.GetService<IMigrator>().MigrateAsync(migrations[index - 1], TestContext.Current.CancellationToken);
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }

        return context;
    }
}

/// <summary>Raw SQL for the job rows a pre-upgrade database holds, written as the old queue wrote them (the competition as group
/// key, <c>{"ParticipantId": ...}</c> as the email payload).</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
    Justification = "Test-only helper: SQL text is fixed, values are always parameters.")]
internal static class LegacyJobs
{
    /// <summary>Creates the legacy queue table, whose owning context no longer exists, as the old schema defined it.</summary>
    public static async Task CreateTableAsync(DbContext context, CancellationToken cancellationToken) =>
        await context.Database.ExecuteSqlRawAsync(
            """
            CREATE SCHEMA IF NOT EXISTS jobs;
            CREATE TABLE IF NOT EXISTS jobs."DispatchJobs" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "CompetitionId" uuid NOT NULL,
                "Type" character varying(30) NOT NULL,
                "PayloadJson" jsonb NOT NULL,
                "Status" character varying(20) NOT NULL,
                "Attempts" integer NOT NULL,
                "LastError" character varying(2000) NULL,
                "NextAttemptAt" timestamp with time zone NULL,
                "LeaseOwner" character varying(200) NULL,
                "LeaseExpiresAt" timestamp with time zone NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone NOT NULL
            );
            """,
            cancellationToken);

    public static async Task<Guid> InsertAsync(
        string connectionString, Guid competitionId, string type, string status, int ago,
        string payloadJson = "{}", int attempts = 0, string? lastError = null)
    {
        var id = Guid.NewGuid();
        await MessagingDb.ExecuteAsync(
            connectionString,
            "INSERT INTO jobs.\"DispatchJobs\" (\"Id\", \"CompetitionId\", \"Type\", \"PayloadJson\", \"Status\", \"Attempts\", \"LastError\", \"CreatedAt\", \"UpdatedAt\") " +
            "VALUES (@id, @competition, @type, @payload::jsonb, @status, @attempts, @error, now() - make_interval(mins => @ago), now() - make_interval(mins => @ago))",
            ("id", id), ("competition", competitionId), ("type", type), ("payload", payloadJson), ("status", status),
            ("attempts", attempts), ("error", (object?)lastError ?? DBNull.Value), ("ago", ago));
        return id;
    }

    public static Task<Guid> InsertEmailAsync(
        string connectionString, Guid competitionId, Guid participantId, string status, int attempts, string? lastError = null) =>
        InsertAsync(
            connectionString, competitionId, "SendResultEmail", status, ago: 1,
            payloadJson: $"{{\"ParticipantId\":\"{participantId}\"}}", attempts: attempts, lastError: lastError);
}
