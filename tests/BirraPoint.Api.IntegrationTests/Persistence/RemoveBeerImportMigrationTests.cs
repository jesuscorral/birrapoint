using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Testcontainers.PostgreSql;

namespace BirraPoint.Api.IntegrationTests.Persistence;

/// <summary>A participant without an account has no place any more: the upgrade stops, says what to do and changes nothing
/// (FR-336). Without one, the import tables go and the participants stay (FR-335).</summary>
public sealed class RemoveBeerImportMigrationTests : IAsyncLifetime
{
    private const string MigrationSuffix = "_RemoveBeerImport";

    private const string ImportTableCount =
        "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'organization' AND table_name IN ('ImportBatches', 'ImportRows')";

    private readonly PostgreSqlContainer _database = new PostgreSqlBuilder("postgres:16-alpine").Build();

    public async ValueTask InitializeAsync() => await _database.StartAsync(TestContext.Current.CancellationToken);

    public ValueTask DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task AParticipantWithoutAnAccountStopsTheUpgradeAndNothingChanges()
    {
        var connectionString = _database.GetConnectionString();
        await using var organization = await BeforeTheMigrationAsync(connectionString);
        await SeedParticipantAsync(connectionString, account: null);

        var error = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(organization));

        Assert.Contains("without an account", error.MessageText, StringComparison.Ordinal);
        Assert.Contains("Reset the database", error.Hint, StringComparison.Ordinal);
        Assert.Equal(2L, await MessagingDb.ScalarAsync(connectionString, ImportTableCount));
    }

    [Fact]
    public async Task ParticipantsWithAnAccountStayAndTheImportTablesGo()
    {
        var connectionString = _database.GetConnectionString();
        await using var organization = await BeforeTheMigrationAsync(connectionString);
        var participant = await SeedParticipantAsync(connectionString, "kc-1");

        await MigrateAsync(organization);

        Assert.Equal("kc-1", await MessagingDb.ScalarAsync(
            connectionString, "SELECT \"KeycloakUserId\" FROM organization.\"Participants\" WHERE \"Id\" = @id", ("id", participant)));
        Assert.Equal(0L, await MessagingDb.ScalarAsync(connectionString, ImportTableCount));
        Assert.Equal("NO", await MessagingDb.ScalarAsync(
            connectionString,
            "SELECT is_nullable FROM information_schema.columns WHERE table_schema = 'organization' " +
            "AND table_name = 'Participants' AND column_name = 'KeycloakUserId'"));
    }

    private static async Task<Guid> SeedParticipantAsync(string connectionString, string? account)
    {
        var id = Guid.NewGuid();
        await MessagingDb.ExecuteAsync(
            connectionString,
            "INSERT INTO organization.\"Participants\" (\"Id\", \"CompetitionId\", \"Name\", \"Email\", \"KeycloakUserId\", \"CreatedAt\", \"UpdatedAt\") " +
            "VALUES (@id, @competition, 'Legacy Brewer', 'legacy@brew.example', NULLIF(@account, ''), now(), now())",
            ("id", id), ("competition", await LegacySeed.CompetitionAsync(connectionString)), ("account", account ?? string.Empty));
        return id;
    }

    private static Task MigrateAsync(DbContext context) =>
        context.GetService<IMigrator>().MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);

    private static async Task<DbContext> BeforeTheMigrationAsync(string connectionString)
    {
        var context = new OrganizationDbContext(new DbContextOptionsBuilder<OrganizationDbContext>().UseNpgsql(connectionString).Options);
        await LegacySeed.MigrateToBeforeAsync(context, MigrationSuffix);
        return context;
    }
}
