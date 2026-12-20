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
using Testcontainers.PostgreSql;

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

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16").Build();

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    ValueTask IAsyncDisposable.DisposeAsync() => _container.DisposeAsync();

    [Fact]
    public async Task JobRowsBecomeDeliveriesAndPipelineRowsWithTheirStatusesAttemptsAndErrors()
    {
        var connectionString = await CreateDatabaseAsync();
        await using (var db = TestDb.Connect(connectionString))
        {
            await db.Jobs.Database.MigrateAsync(TestContext.Current.CancellationToken);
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
        var builder = new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = $"backfill_{Guid.NewGuid():N}",
        };
        await using var admin = new NpgsqlConnection(_container.GetConnectionString());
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

/// <summary>
/// A <c>BundleZip</c> job still <c>Pending</c> when the application is upgraded is processed by the old job worker, whose
/// handler now only forwards it as the new message, so the consumer builds the archive, creates the delivery and sends the
/// email exactly once, and the job ends <c>Completed</c> (FR-142, R-151-6). The database is prepared before the host starts:
/// every context migrated, the Publication one held just before the <c>ResultsPipelineAndDeliveries</c> migration, a finalized
/// competition with one participant and entry, the entry's stored score sheet, a <c>Completed</c> <c>GeneratePdfs</c> job and the
/// <c>Pending</c> <c>BundleZip</c> job; the host's own startup migration then applies the backfill.
/// </summary>
public sealed class LegacyDispatchForwarderTests(LegacyDispatchForwarderApiFactory factory) : IClassFixture<LegacyDispatchForwarderApiFactory>
{
    [Fact]
    public async Task APendingBundleZipJobBuildsTheArchiveOnTheNewConsumerAndTheParticipantIsEmailedOnce()
    {
        _ = factory.Server;
        var sender = (FakeEmailSender)factory.Services.GetRequiredService<IEmailSender>();

        await EventualAssert.EqualAsync(
            "Completed", JobStatusAsync, "the legacy job completed", EventualAssert.PipelineTimeout);
        await EventualAssert.EqualAsync(
            1, () => Task.FromResult(sender.SentCount(factory.ParticipantEmail)), "the participant was emailed", EventualAssert.PipelineTimeout);
        await EventualAssert.OutboxDrainedAsync(factory.ConnectionString, EventualAssert.PipelineTimeout);

        var pipeline = Expect.NotNull(await DispatchDb.PipelineAsync(factory.ConnectionString, factory.CompetitionId));
        Assert.Equal("Completed", pipeline.SheetsStatus);
        Assert.Equal("Completed", pipeline.ArchiveStatus);
        var archive = Expect.NotNull(await DispatchDb.ArchiveAsync(factory.ConnectionString, factory.CompetitionId));
        var pdf = Assert.Single((await DispatchDb.ZipEntriesAsync(archive.Bytes)).Values);
        Assert.Equal(LegacyDispatchForwarderApiFactory.SheetBytes, pdf);
        var delivery = Expect.NotNull(await DispatchDb.DeliveryAsync(factory.ConnectionString, factory.CompetitionId, factory.ParticipantId));
        Assert.Equal("Completed", delivery.Status);
        Assert.Equal(1, sender.SentCount(factory.ParticipantEmail));
    }

    private async Task<string> JobStatusAsync() =>
        (string)(await MessagingDb.ScalarAsync(
            factory.ConnectionString, "SELECT \"Status\" FROM jobs.\"DispatchJobs\" WHERE \"Id\" = @id", ("id", factory.BundleZipJobId)))!;
}

/// <summary>Hosts the API in the production topology (startup migrations on) over a database prepared as described on
/// <see cref="LegacyDispatchForwarderTests"/>.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal",
    Justification = "xUnit requires fixtures used in public test-class constructors (IClassFixture<T>) to be public.")]
public sealed class LegacyDispatchForwarderApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    internal static readonly byte[] SheetBytes = "%PDF-1.4 legacy score sheet"u8.ToArray();

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16").Build();

    public string ConnectionString => _container.GetConnectionString();

    public Guid CompetitionId { get; private set; }

    public Guid ParticipantId { get; private set; }

    public Guid BundleZipJobId { get; private set; }

    public string ParticipantEmail { get; } = $"legacy-results-{Guid.NewGuid():N}@brew.example";

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        await using var db = TestDb.Connect(ConnectionString);
        foreach (var context in new DbContext[] { db.Jobs, db.Audit, db.Messaging, db.Catalog, db.Judging, db.Organization })
        {
            await context.Database.MigrateAsync();
        }

        var publicationMigrations = db.Publication.Database.GetMigrations().ToList();
        var index = publicationMigrations.FindIndex(m => m.EndsWith("_ResultsPipelineAndDeliveries", StringComparison.Ordinal));
        if (index < 1)
        {
            Assert.Fail($"The Publication context has no '*_ResultsPipelineAndDeliveries' migration after InitialCreate (FR-142); migrations: [{string.Join(", ", publicationMigrations)}].");
        }

        await db.Publication.GetService<IMigrator>().MigrateAsync(publicationMigrations[index - 1]);

        var competition = OrganizationSeed.Competition(
            $"Legacy results {Guid.NewGuid():N}", "Venue", new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 3), "legacy-organizer",
            CompetitionState.Finalized);
        db.Competitions.Add(competition);
        var participant = new Participant { CompetitionId = competition.Id, Name = "Legacy Brewer", Email = ParticipantEmail };
        db.Participants.Add(participant);
        var entry = new BeerEntry
        {
            CompetitionId = competition.Id,
            ParticipantId = participant.Id,
            BeerName = "Legacy Beer",
            StyleCode = "21A",
            BlindCode = $"B{Guid.NewGuid():N}"[..8],
        };
        db.BeerEntries.Add(entry);
        await db.Organization.SaveChangesAsync();
        db.GeneratedScoreSheets.Add(new GeneratedScoreSheet { BeerEntryId = entry.Id, PdfBytes = SheetBytes, GeneratedAt = DateTimeOffset.UtcNow });
        await db.Publication.SaveChangesAsync();

        CompetitionId = competition.Id;
        ParticipantId = participant.Id;
        await LegacyJobs.InsertAsync(ConnectionString, CompetitionId, "GeneratePdfs", "Completed", ago: 2);
        BundleZipJobId = await LegacyJobs.InsertAsync(ConnectionString, CompetitionId, "BundleZip", "Pending", ago: 1);
    }

    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        await base.DisposeAsync();
        await _container.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Production");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:db"] = _container.GetConnectionString(),
                ["Database:MigrateOnStartup"] = "true",
                ["Frontend:BaseUrl"] = "http://localhost:4200",
                // Production env enforces a non-placeholder admin secret at startup.
                ["Keycloak:AdminClientSecret"] = "integration-test-secret",
                ["Messaging:WaitUntilStarted"] = "true",
                ["Dispatch:SafetyNetPollInterval"] = "00:00:01",
            });
        });

        builder.ConfigureServices(services =>
        {
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Authority = null;
                options.TokenValidationParameters = TestJwtIssuer.ValidationParameters;
            });

            services.RemoveAll<IKeycloakAdminClient>();
            services.AddSingleton<IKeycloakAdminClient, FakeKeycloakAdminClient>();

            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender, FakeEmailSender>();
        });
    }
}

/// <summary>Raw SQL for the job rows a pre-upgrade database holds, written as the old queue wrote them (the competition as group
/// key, <c>{"ParticipantId": ...}</c> as the email payload).</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
    Justification = "Test-only helper: SQL text is fixed, values are always parameters.")]
internal static class LegacyJobs
{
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
