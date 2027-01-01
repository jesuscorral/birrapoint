using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Catalog.Persistence;
using BirraPoint.Common.Messaging;
using BirraPoint.Common.Persistence;
using BirraPoint.Common.Persistence.Audit;
using BirraPoint.Host.Common.Persistence;
using BirraPoint.Judging.Persistence;
using BirraPoint.Organization.Persistence;
using BirraPoint.Publication.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace BirraPoint.Api.IntegrationTests.Persistence;

/// <summary>
/// The legacy <c>jobs."DispatchJobs"</c> queue is dropped by a <c>DropLegacyJobs</c> migration of the messaging
/// context. It refuses to run while the queue holds undelivered (<c>Pending</c>/<c>Running</c>) rows so no dispatch is
/// lost, and startup checks that before any context migrates. The legacy table is created here by raw SQL because the
/// context that owned it no longer exists.
/// </summary>
public sealed class LegacyJobsDropMigrationTests : IAsyncLifetime
{
    private const string DropMigrationSuffix = "_DropLegacyJobs";

    private readonly TestDatabase _database = new();

    public async ValueTask InitializeAsync() => await _database.StartAsync();

    ValueTask IAsyncDisposable.DisposeAsync() => _database.DisposeAsync();

    [Theory]
    [InlineData("Pending")]
    [InlineData("Running")]
    public async Task DropIsRefusedWhileAnUndeliveredRowExists(string status)
    {
        await using var context = await MessagingAtPreviousMigrationAsync();
        await CreateLegacyQueueAsync(context);
        await InsertJobAsync(context, status);

        var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
            context.GetService<IMigrator>().MigrateAsync(cancellationToken: TestContext.Current.CancellationToken));

        var pg = Assert.IsType<PostgresException>(ex is PostgresException ? ex : ex.InnerException);
        Assert.Equal(PostgresErrorCodes.RaiseException, pg.SqlState);
        Assert.True(await TableExistsAsync(context, "jobs", "DispatchJobs"));
    }

    [Fact]
    public async Task DropSucceedsWithOnlyCompletedAndFailedRowsAndRemovesTheSchema()
    {
        await using var context = await MessagingAtPreviousMigrationAsync();
        await CreateLegacyQueueAsync(context);
        await InsertJobAsync(context, "Completed");
        await InsertJobAsync(context, "Failed");

        await context.GetService<IMigrator>().MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(await TableExistsAsync(context, "jobs", "DispatchJobs"));
        Assert.False(await SchemaExistsAsync(context, "jobs"));
    }

    [Fact]
    public async Task DropPassesOnAFreshDatabaseWithoutTheJobsSchema()
    {
        await using var context = new MessagingDbContext(Options<MessagingDbContext>(_database.GetConnectionString()));

        await context.GetService<IMigrator>().MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(await SchemaExistsAsync(context, "jobs"));
    }

    [Fact]
    public async Task StartupMigratesNothingWhileTheLegacyQueueHoldsAPendingRow()
    {
        var connectionString = _database.GetConnectionString();
        await using (var seed = new MessagingDbContext(Options<MessagingDbContext>(connectionString)))
        {
            await CreateLegacyQueueAsync(seed);
            await InsertJobAsync(seed, "Pending");
            await SeedBackfillHistoryAsync(seed);
        }

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            StartupMigrations.MigrateAllAsync(StartupServices(), StartupConfiguration(connectionString), TestContext.Current.CancellationToken));

        Assert.Contains("undelivered", ex.Message, StringComparison.OrdinalIgnoreCase);
        await using var probe = new MessagingDbContext(Options<MessagingDbContext>(connectionString));
        Assert.Equal(2, await CountHistoryTablesAsync(probe)); // only the seeded backfill histories
    }

    [Fact]
    public async Task StartupRefusesWhenTheLegacyQueueExistsButTheBackfillMigrationsNeverRan()
    {
        var connectionString = _database.GetConnectionString();
        await using (var seed = new MessagingDbContext(Options<MessagingDbContext>(connectionString)))
        {
            await CreateLegacyQueueAsync(seed);
            await InsertJobAsync(seed, "Completed");
        }

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            StartupMigrations.MigrateAllAsync(StartupServices(), StartupConfiguration(connectionString), TestContext.Current.CancellationToken));

        Assert.Contains("20261219215608_InvitationSendQueuedAt", ex.Message, StringComparison.Ordinal);
        Assert.Contains("20261220112439_ResultsPipelineAndDeliveries", ex.Message, StringComparison.Ordinal);
        Assert.Contains("previous release", ex.Message, StringComparison.OrdinalIgnoreCase);
        await using var probe = new MessagingDbContext(Options<MessagingDbContext>(connectionString));
        Assert.True(await TableExistsAsync(probe, "jobs", "DispatchJobs"));
        Assert.Equal(0, await CountHistoryTablesAsync(probe));
    }

    private static async Task SeedBackfillHistoryAsync(DbContext context) =>
        await context.Database.ExecuteSqlRawAsync(
            """
            CREATE SCHEMA IF NOT EXISTS organization;
            CREATE SCHEMA IF NOT EXISTS publication;
            CREATE TABLE organization."__EFMigrationsHistory" ("MigrationId" character varying(150) NOT NULL PRIMARY KEY, "ProductVersion" character varying(32) NOT NULL);
            CREATE TABLE publication."__EFMigrationsHistory" ("MigrationId" character varying(150) NOT NULL PRIMARY KEY, "ProductVersion" character varying(32) NOT NULL);
            INSERT INTO organization."__EFMigrationsHistory" VALUES ('20261219215608_InvitationSendQueuedAt', '10.0.0');
            INSERT INTO publication."__EFMigrationsHistory" VALUES ('20261220112439_ResultsPipelineAndDeliveries', '10.0.0');
            """,
            TestContext.Current.CancellationToken);

    /// <summary>A messaging context migrated up to the migration just before the legacy jobs drop. Fails with a clear
    /// message while that migration does not exist.</summary>
    private async Task<MessagingDbContext> MessagingAtPreviousMigrationAsync()
    {
        var context = new MessagingDbContext(Options<MessagingDbContext>(_database.GetConnectionString()));
        try
        {
            var migrations = context.Database.GetMigrations().ToList();
            var dropIndex = migrations.FindIndex(m => m.EndsWith(DropMigrationSuffix, StringComparison.Ordinal));
            if (dropIndex < 1)
            {
                Assert.Fail($"The messaging context has no '*{DropMigrationSuffix}' migration after InitialCreate; migrations: [{string.Join(", ", migrations)}].");
            }

            await context.GetService<IMigrator>().MigrateAsync(migrations[dropIndex - 1], TestContext.Current.CancellationToken);
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }

        return context;
    }

    private static MigrationTarget Target<T>() where T : BirraPointDbContext =>
        new(typeof(T).Name.Replace("DbContext", string.Empty, StringComparison.Ordinal),
            connectionString => (T)Activator.CreateInstance(typeof(T), Options<T>(connectionString), null)!);

    private static ServiceProvider StartupServices()
    {
        var services = new ServiceCollection().AddLogging().AddSingleton(new MessagingTopology(new TransportChoice((Uri?)null), []));
        foreach (var target in new[]
                 {
                     Target<AuditDbContext>(),
                     Target<MessagingDbContext>(),
                     Target<CatalogDbContext>(),
                     Target<OrganizationDbContext>(),
                     Target<JudgingDbContext>(),
                     Target<PublicationDbContext>(),
                 })
        {
            services.AddSingleton(target);
        }

        return services.BuildServiceProvider();
    }

    private static IConfiguration StartupConfiguration(string connectionString) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:db"] = connectionString })
            .Build();

    private static DbContextOptions<T> Options<T>(string connectionString) where T : DbContext =>
        new DbContextOptionsBuilder<T>().UseNpgsql(connectionString).Options;

    private static async Task CreateLegacyQueueAsync(DbContext context) =>
        await context.Database.ExecuteSqlRawAsync(
            """
            CREATE SCHEMA IF NOT EXISTS jobs;
            CREATE TABLE jobs."DispatchJobs" (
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
            TestContext.Current.CancellationToken);

    private static async Task InsertJobAsync(DbContext context, string status)
    {
#pragma warning disable EF1003 // Status comes from test constants.
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO jobs.\"DispatchJobs\" (\"Id\", \"CompetitionId\", \"Type\", \"PayloadJson\", \"Status\", \"Attempts\", \"CreatedAt\", \"UpdatedAt\") " +
            $"VALUES ('{Guid.NewGuid()}', '{Guid.NewGuid()}', 'legacy.job', '{{{{}}}}'::jsonb, '{status}', 0, now(), now())",
            TestContext.Current.CancellationToken);
#pragma warning restore EF1003
    }

    private static Task<bool> TableExistsAsync(DbContext context, string schema, string table) =>
        ScalarAsync(context,
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = @a AND table_name = @b", schema, table);

    private static Task<bool> SchemaExistsAsync(DbContext context, string schema) =>
        ScalarAsync(context, "SELECT count(*) FROM information_schema.schemata WHERE schema_name = @a", schema, null);

    private static async Task<bool> ScalarAsync(DbContext context, string sql, string a, string? b) =>
        await ScalarCountAsync(context, sql, a, b) > 0;

    private static async Task<long> CountHistoryTablesAsync(DbContext context) =>
        await ScalarCountAsync(context,
            "SELECT count(*) FROM information_schema.tables WHERE table_name = '__EFMigrationsHistory' AND @a <> ''", "x", null);

    private static async Task<long> ScalarCountAsync(DbContext context, string sql, string a, string? b)
    {
        var connection = (NpgsqlConnection)context.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
        }

#pragma warning disable CA2100 // Only the constant queries above reach this helper.
        await using var command = new NpgsqlCommand(sql, connection);
#pragma warning restore CA2100
        command.Parameters.AddWithValue("a", a);
        if (b is not null)
        {
            command.Parameters.AddWithValue("b", b);
        }

        return (long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }
}
