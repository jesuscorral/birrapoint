using BirraPoint.Judging.Persistence;
using BirraPoint.Organization.Persistence;
using BirraPoint.Publication.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Testcontainers.PostgreSql;

namespace BirraPoint.Api.IntegrationTests.Persistence;

/// <summary>
/// FR-128: the legacy outbox/inbox tables are dropped by a <c>DropLegacyOutbox</c> migration per module context, and
/// the migration refuses to run while an outbox holds undelivered (<c>Pending</c>/<c>Delivering</c>) rows, so no
/// event is lost. Each test migrates a fresh database step by step.
/// </summary>
public sealed class LegacyOutboxDropMigrationTests : IAsyncLifetime
{
    private const string DropMigrationSuffix = "_DropLegacyOutbox";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16").Build();

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    ValueTask IAsyncDisposable.DisposeAsync() => _container.DisposeAsync();

    public static TheoryData<string> OutboxSchemas => ["organization", "judging"];

    [Theory]
    [MemberData(nameof(OutboxSchemas))]
    public async Task DropIsRefusedWhileAPendingRowExists(string schema) =>
        await AssertDropIsRefusedAsync(schema, "Pending");

    [Theory]
    [MemberData(nameof(OutboxSchemas))]
    public async Task DropIsRefusedWhileADeliveringRowExists(string schema) =>
        await AssertDropIsRefusedAsync(schema, "Delivering");

    [Theory]
    [MemberData(nameof(OutboxSchemas))]
    public async Task DropSucceedsWithOnlyDeliveredAndDeadRows(string schema)
    {
        await using var context = await ContextAtPreviousMigrationAsync(schema);
        await InsertOutboxRowAsync(context, schema, "Delivered");
        await InsertOutboxRowAsync(context, schema, "Dead");

        await context.GetService<IMigrator>().MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(await TableExistsAsync(context, schema, "OutboxMessages"));
        Assert.False(await TableExistsAsync(context, schema, "InboxMessages"));
    }

    [Theory]
    [MemberData(nameof(OutboxSchemas))]
    public async Task DropSucceedsWithEmptyTables(string schema)
    {
        await using var context = await ContextAtPreviousMigrationAsync(schema);

        await context.GetService<IMigrator>().MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(await TableExistsAsync(context, schema, "OutboxMessages"));
        Assert.False(await TableExistsAsync(context, schema, "InboxMessages"));
    }

    [Fact]
    public async Task PublicationMigrationDropsItsInbox()
    {
        await using var context = await ContextAtPreviousMigrationAsync("publication");
        Assert.True(await TableExistsAsync(context, "publication", "InboxMessages"));

        await context.GetService<IMigrator>().MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(await TableExistsAsync(context, "publication", "InboxMessages"));
    }

    private async Task AssertDropIsRefusedAsync(string schema, string status)
    {
        await using var context = await ContextAtPreviousMigrationAsync(schema);
        await InsertOutboxRowAsync(context, schema, status);

        var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
            context.GetService<IMigrator>().MigrateAsync(cancellationToken: TestContext.Current.CancellationToken));

        var pg = Assert.IsType<PostgresException>(ex is PostgresException ? ex : ex.InnerException);
        Assert.Equal(PostgresErrorCodes.RaiseException, pg.SqlState);
        Assert.True(await TableExistsAsync(context, schema, "OutboxMessages"));
    }

    /// <summary>A fresh database whose <paramref name="schema"/> context is migrated up to the migration just before
    /// the legacy drop. Fails with a clear message while that migration does not exist.</summary>
    private async Task<DbContext> ContextAtPreviousMigrationAsync(string schema)
    {
        var builder = new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = $"drop_{Guid.NewGuid():N}",
        };
        await using (var admin = new NpgsqlConnection(_container.GetConnectionString()))
        {
            await admin.OpenAsync(TestContext.Current.CancellationToken);
#pragma warning disable CA2100 // Test-generated database name (a Guid), no user input.
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{builder.Database}\"", admin);
#pragma warning restore CA2100
            await create.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        DbContext context = schema switch
        {
            "organization" => new OrganizationDbContext(Options<OrganizationDbContext>(builder.ConnectionString)),
            "judging" => new JudgingDbContext(Options<JudgingDbContext>(builder.ConnectionString)),
            "publication" => new PublicationDbContext(Options<PublicationDbContext>(builder.ConnectionString)),
            _ => throw new ArgumentOutOfRangeException(nameof(schema), schema, null),
        };

        var migrations = context.Database.GetMigrations().ToList();
        var dropIndex = migrations.FindIndex(m => m.EndsWith(DropMigrationSuffix, StringComparison.Ordinal));
        if (dropIndex < 1)
        {
            await context.DisposeAsync();
            Assert.Fail($"The {schema} context has no '*{DropMigrationSuffix}' migration after InitialCreate (FR-128); migrations: [{string.Join(", ", migrations)}].");
        }

        await context.GetService<IMigrator>().MigrateAsync(migrations[dropIndex - 1], TestContext.Current.CancellationToken);
        return context;
    }

    private static DbContextOptions<T> Options<T>(string connectionString) where T : DbContext =>
        new DbContextOptionsBuilder<T>().UseNpgsql(connectionString).Options;

    private static async Task InsertOutboxRowAsync(DbContext context, string schema, string status)
    {
#pragma warning disable EF1003 // Schema comes from a closed test set and status from test constants.
        await context.Database.ExecuteSqlRawAsync(
            $"INSERT INTO {schema}.\"OutboxMessages\" (\"Id\", \"Type\", \"Version\", \"OccurredAt\", \"PayloadJson\", \"Status\", \"Attempts\") " +
            $"VALUES ('{Guid.NewGuid()}', 'legacy.event', 1, now(), '{{{{}}}}'::jsonb, '{status}', 0)",
            TestContext.Current.CancellationToken);
#pragma warning restore EF1003
    }

    private static async Task<bool> TableExistsAsync(DbContext context, string schema, string table)
    {
        var connection = (NpgsqlConnection)context.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
        }

        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = @schema AND table_name = @table", connection);
        command.Parameters.AddWithValue("schema", schema);
        command.Parameters.AddWithValue("table", table);
        return (long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))! > 0;
    }
}
