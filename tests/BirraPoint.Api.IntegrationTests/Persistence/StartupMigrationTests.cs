using BirraPoint.Api.IntegrationTests.TestHost;
using BuildingBlocks.EmailSender;
using BuildingBlocks.Keycloak.Admin;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace BirraPoint.Api.IntegrationTests.Persistence;

/// <summary>
/// Production-shaped host (<c>Database:MigrateOnStartup</c>) over an empty PostgreSQL container, optionally
/// prepared by <see cref="SeedSql"/> before the host starts.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal",
    Justification = "xUnit requires fixtures used in public test-class constructors (IClassFixture<T>) to be public.")]
public abstract class StartupMigrationApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly TestDatabase _database = new();

    public string ConnectionString => _database.GetConnectionString();

    protected virtual string? SeedSql => null;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
        Justification = "Test-only statements built from constants; no user input.")]
    public async ValueTask InitializeAsync()
    {
        await _database.StartAsync();
        if (SeedSql is not null)
        {
            await using var connection = new NpgsqlConnection(ConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(SeedSql, connection);
            await command.ExecuteNonQueryAsync();
        }
    }

    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        await base.DisposeAsync();
        await _database.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Production");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:db"] = ConnectionString,
                ["Database:MigrateOnStartup"] = "true",
                ["Frontend:BaseUrl"] = "http://localhost:4200",
                ["Keycloak:AdminClientSecret"] = "integration-test-secret",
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

[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal",
    Justification = "xUnit requires fixtures used in public test-class constructors (IClassFixture<T>) to be public.")]
public sealed class EmptyDatabaseApiFactory : StartupMigrationApiFactory;

/// <summary>A database built by the single shared history of the previous layout: <c>migrations."__EFMigrationsHistory"</c>.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal",
    Justification = "xUnit requires fixtures used in public test-class constructors (IClassFixture<T>) to be public.")]
public sealed class SharedHistoryDatabaseApiFactory : StartupMigrationApiFactory
{
    protected override string? SeedSql =>
        """
        CREATE SCHEMA migrations;
        CREATE TABLE migrations."__EFMigrationsHistory" ("MigrationId" varchar(150) PRIMARY KEY, "ProductVersion" varchar(32) NOT NULL);
        INSERT INTO migrations."__EFMigrationsHistory" VALUES ('20261108203847_InitialCreate', '10.0.0');
        """;
}

/// <summary>
/// Every store migrates on its own (FR-097, FR-098): after startup on an empty database each schema owns an
/// <c>__EFMigrationsHistory</c> with its <c>InitialCreate</c> baseline (and the legacy outbox drop where a module had one), the shared <c>migrations</c> schema
/// is gone and the BJCP catalog is seeded; a second start applies nothing; a database that still carries the
/// shared history is refused with the reset instruction.
/// </summary>
public sealed class StartupMigrationTests(EmptyDatabaseApiFactory empty, SharedHistoryDatabaseApiFactory shared)
    : IClassFixture<EmptyDatabaseApiFactory>, IClassFixture<SharedHistoryDatabaseApiFactory>
{
    private static readonly string[] Schemas = ["audit", "catalog", "organization", "judging", "publication"];

    private static readonly string[] SchemasWithLegacyOutboxDrop = ["organization", "judging", "publication"];

    [Fact]
    public async Task StartupOnAnEmptyDatabaseGivesEverySchemaItsOwnHistoryWithOneBaselineAndSeedsTheCatalog()
    {
        _ = empty.Server;

        foreach (var schema in Schemas)
        {
            var applied = await QueryAsync(
                empty.ConnectionString, $"""SELECT "MigrationId" FROM {schema}."__EFMigrationsHistory" ORDER BY "MigrationId" """);
            Assert.EndsWith("_InitialCreate", applied[0], StringComparison.Ordinal);

            // The modules that owned a legacy outbox or inbox carry the migration that drops it (FR-128) after the baseline.
            if (SchemasWithLegacyOutboxDrop.Contains(schema))
            {
                // Organization and Publication each carry their background-work migration after the drop (ADR-0047).
                var backgroundWorkMigration = schema switch
                {
                    "organization" => "_InvitationSendQueuedAt",
                    "publication" => "_ResultsPipelineAndDeliveries",
                    _ => null,
                };
                var laterMigrations = schema == "organization" ? 11 : 0;
                Assert.Equal((backgroundWorkMigration is null ? 2 : 3) + laterMigrations, applied.Count);
                Assert.EndsWith("_DropLegacyOutbox", applied[1], StringComparison.Ordinal);
                if (backgroundWorkMigration is not null)
                {
                    Assert.EndsWith(backgroundWorkMigration, applied[2], StringComparison.Ordinal);
                }

                // The public identifier of published competitions (FR-184), then judge applications (FR-215), brewer
                // registration, allergies (FR-251), the version of a beer (FR-268), the Stripe account (FR-276), paid entries (FR-293)
                // and their confirmation (FR-309), and the end of judge provisioning (FR-329) and of the beer import (FR-336).
                if (schema == "organization")
                {
                    Assert.EndsWith("_CompetitionSlug", applied[3], StringComparison.Ordinal);
                    Assert.EndsWith("_JudgeApplications", applied[4], StringComparison.Ordinal);
                    Assert.EndsWith("_BrewerRegistration", applied[5], StringComparison.Ordinal);
                    Assert.EndsWith("_JudgeAllergies", applied[6], StringComparison.Ordinal);
                    Assert.EndsWith("_BrewerEntryVersion", applied[7], StringComparison.Ordinal);
                    Assert.EndsWith("_StripeAccount", applied[8], StringComparison.Ordinal);
                    Assert.EndsWith("_PaidEntries", applied[9], StringComparison.Ordinal);
                    Assert.EndsWith("_PaymentConfirmation", applied[10], StringComparison.Ordinal);
                    Assert.EndsWith("_RemoveJudgeProvisioning", applied[11], StringComparison.Ordinal);
                    Assert.EndsWith("_RemoveBeerImport", applied[12], StringComparison.Ordinal);
                    Assert.EndsWith("_AddAccountErasures", applied[13], StringComparison.Ordinal);
                }
            }
            else
            {
                Assert.Single(applied);
            }
        }

        var migrationsSchema = await QueryAsync(
            empty.ConnectionString, "SELECT schema_name FROM information_schema.schemata WHERE schema_name = 'migrations'");
        Assert.Empty(migrationsSchema);

        var publicHistory = await QueryAsync(
            empty.ConnectionString, "SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_name = '__EFMigrationsHistory'");
        Assert.Empty(publicHistory);

        var styles = await QueryAsync(empty.ConnectionString, """SELECT count(*)::text FROM catalog."BjcpStyles" """);
        Assert.Equal("125", Assert.Single(styles));
    }

    [Fact]
    public async Task ASecondStartupAppliesNothing()
    {
        _ = empty.Server;
        var before = await HistorySnapshotAsync(empty.ConnectionString);

        await using var second = empty.WithWebHostBuilder(_ => { });
        _ = second.Server;

        Assert.Equal(before, await HistorySnapshotAsync(empty.ConnectionString));
        Assert.Equal(Schemas.Length, before.Count);
    }

    [Fact]
    public async Task StartupOnADatabaseWithTheSharedHistoryFailsNamingTheResetCommandAndCreatesNothing()
    {
        var ex = Record.Exception(() => _ = shared.Server);

        Assert.NotNull(ex);
        Assert.Contains("Reset database", Flatten(ex), StringComparison.Ordinal);

        var created = await QueryAsync(
            shared.ConnectionString,
            "SELECT table_schema || '.' || table_name FROM information_schema.tables " +
            "WHERE table_schema IN ('catalog', 'organization', 'judging', 'publication', 'audit')");
        Assert.Empty(created);
    }

    private static async Task<List<string>> HistorySnapshotAsync(string connectionString)
    {
        var snapshot = new List<string>();
        foreach (var schema in Schemas)
        {
            var rows = await QueryAsync(
                connectionString, $"""SELECT "MigrationId" FROM {schema}."__EFMigrationsHistory" ORDER BY "MigrationId" """);
            snapshot.Add($"{schema}:{string.Join(",", rows)}");
        }

        return snapshot;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
        Justification = "Test-only statements built from constants; no user input.")]
    private static async Task<List<string>> QueryAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        var rows = new List<string>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }

    private static string Flatten(Exception ex)
    {
        var messages = new List<string>();
        for (var current = ex; current is not null; current = current.InnerException)
        {
            messages.Add(current.Message);
        }

        return string.Join(" | ", messages);
    }
}
