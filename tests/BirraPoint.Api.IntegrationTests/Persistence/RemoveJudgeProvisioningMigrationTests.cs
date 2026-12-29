using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Testcontainers.PostgreSql;

namespace BirraPoint.Api.IntegrationTests.Persistence;

/// <summary>A judge without an account has no place any more: the upgrade stops, says what to do and changes nothing
/// (FR-329). Without one, the tables of the old path go and the judges stay (FR-328).</summary>
public sealed class RemoveJudgeProvisioningMigrationTests : IAsyncLifetime
{
    private const string MigrationSuffix = "_RemoveJudgeProvisioning";

    private readonly PostgreSqlContainer _database = new PostgreSqlBuilder("postgres:16-alpine").Build();

    public async ValueTask InitializeAsync() => await _database.StartAsync(TestContext.Current.CancellationToken);

    public ValueTask DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task AJudgeWithoutAnAccountStopsTheUpgradeAndNothingChanges()
    {
        var connectionString = _database.GetConnectionString();
        await using var organization = await BeforeTheMigrationAsync(connectionString);
        var competition = await LegacySeed.CompetitionAsync(connectionString);
        var judge = await LegacySeed.JudgeAsync(connectionString, competition);

        var error = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(organization));

        Assert.Contains("without an account", error.MessageText, StringComparison.Ordinal);
        Assert.Contains("Reset the database", error.Hint, StringComparison.Ordinal);
        Assert.Equal("Pending", await LegacySeed.InvitationStatusAsync(connectionString, judge));
    }

    [Fact]
    public async Task JudgesWithAnAccountStayAndTheTablesOfTheOldPathGo()
    {
        var connectionString = _database.GetConnectionString();
        await using var organization = await BeforeTheMigrationAsync(connectionString);
        var competition = await LegacySeed.CompetitionAsync(connectionString);
        var judge = await LegacySeed.JudgeAsync(connectionString, competition);
        await MessagingDb.ExecuteAsync(
            connectionString, "UPDATE organization.\"Judges\" SET \"KeycloakUserId\" = 'kc-1' WHERE \"Id\" = @id", ("id", judge));

        await MigrateAsync(organization);

        Assert.Equal("kc-1", await MessagingDb.ScalarAsync(
            connectionString, "SELECT \"KeycloakUserId\" FROM organization.\"Judges\" WHERE \"Id\" = @id", ("id", judge)));
        Assert.Equal(0L, await MessagingDb.ScalarAsync(
            connectionString,
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'organization' " +
            "AND table_name IN ('Invitations', 'JudgeImportBatches', 'JudgeImportRows')"));
        Assert.Equal("NO", await MessagingDb.ScalarAsync(
            connectionString,
            "SELECT is_nullable FROM information_schema.columns WHERE table_schema = 'organization' " +
            "AND table_name = 'Judges' AND column_name = 'KeycloakUserId'"));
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
