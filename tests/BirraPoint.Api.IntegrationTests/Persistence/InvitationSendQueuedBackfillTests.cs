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
using Testcontainers.PostgreSql;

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

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16").Build();

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    ValueTask IAsyncDisposable.DisposeAsync() => _container.DisposeAsync();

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

        await organization.GetService<IMigrator>().MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);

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

        await organization.GetService<IMigrator>().MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(await IsQueuedAsync(connectionString, judgeId));
        Assert.Equal("YES", (string)(await MessagingDb.ScalarAsync(
            connectionString,
            "SELECT is_nullable FROM information_schema.columns " +
            "WHERE table_schema = 'organization' AND table_name = 'Invitations' AND column_name = 'SendQueuedAt'"))!);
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

    private static async Task MigrateJobsAsync(string connectionString)
    {
        await using var db = TestDb.Connect(connectionString);
        await db.Jobs.Database.MigrateAsync(TestContext.Current.CancellationToken);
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

/// <summary>
/// A job still <c>Pending</c> when the application is upgraded is processed by the old job worker, whose handler now only
/// forwards it as the new message, so the consumer sends the invitation exactly once and the job ends <c>Completed</c> (FR-142).
/// The database is prepared before the host starts: every context migrated, the Organization one held just before the
/// <c>InvitationSendQueuedAt</c> migration, one judge with a <c>Pending</c> invitation and one <c>Pending</c> <c>SendInvitation</c>
/// job; the host's own startup migration then applies the backfill.
/// </summary>
public sealed class LegacyJobForwarderTests(LegacyJobForwarderApiFactory factory) : IClassFixture<LegacyJobForwarderApiFactory>
{
    [Fact]
    public async Task APendingSendInvitationJobIsSentOnceByTheNewConsumerAndTheJobCompletes()
    {
        _ = factory.Server;

        var email = (FakeEmailSender)factory.Services.GetRequiredService<IEmailSender>();
        await EventualAssert.EqualAsync(
            1, () => Task.FromResult(email.SentCount(factory.JudgeEmail)), "the forwarded invitation was sent", EventualAssert.PipelineTimeout);
        await EventualAssert.EqualAsync(
            "Completed",
            async () => (string)(await MessagingDb.ScalarAsync(
                factory.ConnectionString, "SELECT \"Status\" FROM jobs.\"DispatchJobs\" WHERE \"Id\" = @id", ("id", factory.JobId)))!,
            "the legacy job completed", EventualAssert.PipelineTimeout);

        await EventualAssert.OutboxDrainedAsync(factory.ConnectionString, EventualAssert.PipelineTimeout);
        Assert.Equal(1, email.SentCount(factory.JudgeEmail));
        await using var connection = await MessagingDb.OpenAsync(factory.ConnectionString);
        await using var command = new NpgsqlCommand(
            "SELECT \"Status\", \"SendQueuedAt\" IS NULL FROM organization.\"Invitations\" WHERE \"JudgeId\" = @id", connection);
        command.Parameters.AddWithValue("id", factory.JudgeId);
        await using var rows = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        Assert.True(await rows.ReadAsync(TestContext.Current.CancellationToken));
        Assert.Equal("Sent", rows.GetString(0));
        Assert.True(rows.GetBoolean(1), "the queued marker is cleared once the invitation is sent");
    }

    // FR-142: a legacy provisioning job still Pending at upgrade is drained into one Keycloak call and ends Completed.
    [Fact]
    public async Task APendingProvisionJobCallsKeycloakOnceAndCompletes()
    {
        _ = factory.Server;
        var keycloak = (FakeKeycloakAdminClient)factory.Services.GetRequiredService<IKeycloakAdminClient>();

        await EventualAssert.EqualAsync(
            "Completed", () => JobStatusAsync(factory.ProvisionJobId), "the legacy provisioning job completed", EventualAssert.PipelineTimeout);
        await EventualAssert.OutboxDrainedAsync(factory.ConnectionString, EventualAssert.PipelineTimeout);

        Assert.Equal(1, keycloak.EnsureCallCount(factory.ProvisionJudgeEmail));
        var email = (FakeEmailSender)factory.Services.GetRequiredService<IEmailSender>();
        Assert.Equal(0, email.SentCount(factory.ProvisionJudgeEmail));
    }

    // FR-142: during a rolling deploy an old instance can still enqueue a SendInvitation job after this host migrated; the
    // invitation then has no queued marker, so the forwarder queues it (Resend) and exactly one email goes out.
    [Fact]
    public async Task ASendInvitationJobInsertedAfterTheStartupMigrationIsQueuedAndSentOnce()
    {
        _ = factory.Server;
        var competitionId = await LegacySeed.CompetitionAsync(factory.ConnectionString);
        var email = $"rolling-{Guid.NewGuid():N}@brew.example";
        var judgeId = await LegacySeed.JudgeAsync(factory.ConnectionString, competitionId, email);
        Assert.False((bool)(await MessagingDb.ScalarAsync(
            factory.ConnectionString,
            "SELECT \"SendQueuedAt\" IS NOT NULL FROM organization.\"Invitations\" WHERE \"JudgeId\" = @id", ("id", judgeId)))!);
        var jobId = await LegacySeed.JobAsync(factory.ConnectionString, competitionId, "SendInvitation", judgeId, "Pending");
        var sender = (FakeEmailSender)factory.Services.GetRequiredService<IEmailSender>();

        await EventualAssert.EqualAsync(
            1, () => Task.FromResult(sender.SentCount(email)), "the late job's invitation was sent", EventualAssert.PipelineTimeout);
        await EventualAssert.EqualAsync("Completed", () => JobStatusAsync(jobId), "the late job completed", EventualAssert.PipelineTimeout);
        await EventualAssert.OutboxDrainedAsync(factory.ConnectionString, EventualAssert.PipelineTimeout);

        Assert.Equal(1, sender.SentCount(email));
        Assert.Equal("Sent", await LegacySeed.InvitationStatusAsync(factory.ConnectionString, judgeId));
    }

    // FR-142: a job whose invitation was already sent sends nothing and still completes.
    [Fact]
    public async Task ASendInvitationJobForAnAlreadySentInvitationSendsNothingAndCompletes()
    {
        _ = factory.Server;
        var sender = (FakeEmailSender)factory.Services.GetRequiredService<IEmailSender>();

        await EventualAssert.EqualAsync(
            "Completed", () => JobStatusAsync(factory.SentJobId), "the job for the sent invitation completed", EventualAssert.PipelineTimeout);
        await EventualAssert.OutboxDrainedAsync(factory.ConnectionString, EventualAssert.PipelineTimeout);

        Assert.Equal(0, sender.SentCount(factory.SentJudgeEmail));
        Assert.Equal("Sent", await LegacySeed.InvitationStatusAsync(factory.ConnectionString, factory.SentJudgeId));
    }

    private async Task<string> JobStatusAsync(Guid jobId) =>
        (string)(await MessagingDb.ScalarAsync(
            factory.ConnectionString, "SELECT \"Status\" FROM jobs.\"DispatchJobs\" WHERE \"Id\" = @id", ("id", jobId)))!;
}

/// <summary>Hosts the API in the production topology (startup migrations on) over a database prepared as described on
/// <see cref="LegacyJobForwarderTests"/>.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal",
    Justification = "xUnit requires fixtures used in public test-class constructors (IClassFixture<T>) to be public.")]
public sealed class LegacyJobForwarderApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16").Build();

    public string ConnectionString => _container.GetConnectionString();

    public Guid JudgeId { get; private set; }

    public Guid JobId { get; private set; }

    public Guid ProvisionJobId { get; private set; }

    public string ProvisionJudgeEmail { get; } = $"provision-{Guid.NewGuid():N}@brew.example";

    public Guid SentJudgeId { get; private set; }

    public Guid SentJobId { get; private set; }

    public string SentJudgeEmail { get; } = $"already-sent-{Guid.NewGuid():N}@brew.example";

    public string JudgeEmail { get; } = $"forwarded-{Guid.NewGuid():N}@brew.example";

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        await using (var db = TestDb.Connect(ConnectionString))
        {
            foreach (var context in new DbContext[] { db.Jobs, db.Audit, db.Messaging, db.Catalog, db.Judging, db.Publication })
            {
                await context.Database.MigrateAsync();
            }

            await LegacySeed.MigrateToBeforeAsync(db.Organization, "_InvitationSendQueuedAt");
        }

        var competitionId = await LegacySeed.CompetitionAsync(ConnectionString);
        JudgeId = await LegacySeed.JudgeAsync(ConnectionString, competitionId, JudgeEmail);
        JobId = await LegacySeed.JobAsync(ConnectionString, competitionId, "SendInvitation", JudgeId, "Pending");

        var provisionJudgeId = await LegacySeed.JudgeAsync(ConnectionString, competitionId, ProvisionJudgeEmail);
        ProvisionJobId = await LegacySeed.JobAsync(ConnectionString, competitionId, "ProvisionJudgeAccount", provisionJudgeId, "Pending");

        SentJudgeId = await LegacySeed.JudgeAsync(ConnectionString, competitionId, SentJudgeEmail);
        await MessagingDb.ExecuteAsync(
            ConnectionString,
            "UPDATE organization.\"Invitations\" SET \"Status\" = 'Sent', \"SentAt\" = now() WHERE \"JudgeId\" = @id", ("id", SentJudgeId));
        SentJobId = await LegacySeed.JobAsync(ConnectionString, competitionId, "SendInvitation", SentJudgeId, "Pending");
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
