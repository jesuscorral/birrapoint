using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Catalog.Domain;
using BirraPoint.Judging.Domain;
using BirraPoint.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BirraPoint.Api.IntegrationTests.Persistence;

/// <summary>
/// One database per test class on the run's shared PostgreSQL 16 server; every migration is applied once, by the fixture.
/// Tests isolate their data with fresh Guids/codes instead of per-test databases.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal",
    Justification = "xUnit requires fixtures used in public test-class constructors (IClassFixture<T>) to be public.")]
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly TestDatabase _database = new();

    public string ConnectionString => _database.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await _database.StartAsync();
        await TestDb.MigrateAsync(_database.GetConnectionString());
    }

    ValueTask IAsyncDisposable.DisposeAsync() => _database.DisposeAsync();
}

/// <summary>
/// Schema-level invariants of the initial schema: the InitialCreate migration applies cleanly and the
/// database enforces the constraints named in data-model.md (computed Total, idempotency
/// unique index, date check constraint, partial unique index for open discrepancy alerts).
/// </summary>
public sealed class SchemaTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>
{
    private TestDb NewContext() => TestDb.Connect(fixture.ConnectionString);

    [Fact]
    public async Task MigrationAppliesCleanlyAndCreatesTheSchema()
    {
        await using var db = NewContext();

        foreach (var context in db.All)
        {
            var applied = await context.Database.GetAppliedMigrationsAsync(cancellationToken: TestContext.Current.CancellationToken);
            Assert.NotEmpty(applied);
        }

        // Spot-check that the core tables exist and are queryable (the fixture's database
        // is shared across this class's tests, so row counts here are not assumed to be zero).
        await db.Evaluations.CountAsync(cancellationToken: TestContext.Current.CancellationToken);
        await db.Competitions.CountAsync(cancellationToken: TestContext.Current.CancellationToken);
        await db.AuditLogs.CountAsync(cancellationToken: TestContext.Current.CancellationToken);
    }

    // FR-068, FR-073, SC-015
    [Fact]
    public async Task EveryTableLivesInItsOwnersSchemaAndPublicHoldsNone()
    {
        var expected = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["catalog"] = ["BjcpStyles"],
            ["organization"] =
            [
                "Competitions", "Organizers", "CompetitionCategories", "CompetitionCategoryStyles", "Participants",
                "AccountErasures", "BeerEntries", "EntryCollaborators", "Judges",
                "JudgeApplications", "JudgeProfiles", "BrewerProfiles", "StripeWebhookEvents", "EntryPayments",
            ],
            ["judging"] =
            [
                "TastingTables", "TableJudges", "TableSamples", "Evaluations", "DiscrepancyAlerts",
            ],
            ["publication"] = ["GeneratedScoreSheets", "ResultsArchives", "ResultsPipelines", "ResultEmailDeliveries"],
            ["audit"] = ["AuditLogs"],
            ["messaging"] = ["InboxState", "OutboxMessage", "OutboxState"],
        };
        foreach (var schema in expected.Keys.ToList())
        {
            expected[schema] = [.. expected[schema], "__EFMigrationsHistory"];
        }

        await using var db = NewContext();
        var connection = (NpgsqlConnection)db.Organization.Database.GetDbConnection();
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT table_schema, table_name FROM information_schema.tables " +
            "WHERE table_schema NOT IN ('pg_catalog', 'information_schema') AND table_type = 'BASE TABLE'", connection);
        var actual = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken))
        {
            while (await reader.ReadAsync(TestContext.Current.CancellationToken))
            {
                actual.Add($"{reader.GetString(0)}.{reader.GetString(1)}");
            }
        }

        var expectedQualified = expected
            .SelectMany(kv => kv.Value.Select(table => $"{kv.Key}.{table}"))
            .Order(StringComparer.Ordinal);

        Assert.Equal(expectedQualified, actual.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(actual, t => t.StartsWith("public.", StringComparison.Ordinal));
    }

    // FR-066, FR-049
    [Fact]
    public async Task BaselineIsASingleInitialCreateMigrationWithTheFullBjcpSeed()
    {
        await using var db = NewContext();

        // Every context's baseline is a single InitialCreate; later features add their own migrations on top of it.
        foreach (var context in db.All)
        {
            var applied = (await context.Database.GetAppliedMigrationsAsync(TestContext.Current.CancellationToken)).ToList();
            Assert.Single(applied, id => id.EndsWith("_InitialCreate", StringComparison.Ordinal));
            Assert.EndsWith("_InitialCreate", applied[0], StringComparison.Ordinal);
        }

        var assembly = typeof(BirraPoint.Catalog.Persistence.CatalogDbContext).Assembly;
        var resource = assembly.GetManifestResourceNames()
            .Single(name => name.EndsWith("bjcp-2021.json", StringComparison.Ordinal));
        await using var stream = assembly.GetManifestResourceStream(resource)!;
        using var document = await System.Text.Json.JsonDocument.ParseAsync(
            stream, cancellationToken: TestContext.Current.CancellationToken);
        var expectedCodes = document.RootElement.EnumerateArray()
            .Select(style => style.GetProperty("code").GetString()!)
            .ToArray();

        var connection = (NpgsqlConnection)db.Organization.Database.GetDbConnection();
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM catalog.\"BjcpStyles\" WHERE \"Code\" = ANY(@codes)", connection);
        command.Parameters.AddWithValue("codes", expectedCodes);
        var seeded = (long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;

        // Other tests in this class insert extra styles into the shared database, so only the seeded codes are counted.
        Assert.Equal(expectedCodes.Length, seeded);
    }

    [Fact]
    public async Task AuditLogsKeepsOnlyTheAuditBlockColumnsWithJsonbData()
    {
        await using var db = NewContext();
        var connection = (NpgsqlConnection)db.Organization.Database.GetDbConnection();
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT column_name, data_type FROM information_schema.columns WHERE table_name = 'AuditLogs'", connection);
        var columns = new Dictionary<string, string>(StringComparer.Ordinal);
        await using (var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken))
        {
            while (await reader.ReadAsync(TestContext.Current.CancellationToken))
            {
                columns[reader.GetString(0)] = reader.GetString(1);
            }
        }

        Assert.Equal(
            ["Action", "ActorUserId", "DataJson", "EntityId", "EntityType", "Id", "OccurredAt"],
            columns.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("jsonb", columns["DataJson"]);
    }

    [Fact]
    public async Task EvaluationTotalIsComputedByTheDatabase()
    {
        await using var db = NewContext();
        var (_, judge, entry, table) = await SeedTableGraphAsync(db);

        var evaluation = NewEvaluation(table.Id, judge.Id, entry.Id,
            aroma: 10, appearance: 2, flavor: 15, mouthfeel: 4, overall: 8);
        db.Evaluations.Add(evaluation);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await using var verify = NewContext();
        var stored = await verify.Evaluations.AsNoTracking().SingleAsync(e => e.Id == evaluation.Id, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(39, stored.Total);
    }

    [Fact]
    public async Task DuplicateEvaluationForSameJudgeAndEntryIsRejected()
    {
        await using var db = NewContext();
        var (_, judge, entry, table) = await SeedTableGraphAsync(db);

        db.Evaluations.Add(NewEvaluation(table.Id, judge.Id, entry.Id));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await using var second = NewContext();
        second.Evaluations.Add(NewEvaluation(table.Id, judge.Id, entry.Id));
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync(TestContext.Current.CancellationToken));
        var pg = Assert.IsType<PostgresException>(ex.InnerException);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, pg.SqlState);
    }

    [Fact]
    public async Task CompetitionWithEndDateBeforeStartDateIsRejected()
    {
        await using var db = NewContext();
        var competition = OrganizationSeed.Competition("Cata Norte 2026", "Bilbao", new DateOnly(2026, 9, 2), new DateOnly(2026, 9, 1), "kc-organizer-1");

        db.Competitions.Add(competition);
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(TestContext.Current.CancellationToken));
        var pg = Assert.IsType<PostgresException>(ex.InnerException);
        Assert.Equal(PostgresErrorCodes.CheckViolation, pg.SqlState);
    }

    [Fact]
    public async Task OnlyOneOpenDiscrepancyAlertPerTableAndEntry()
    {
        await using var db = NewContext();
        var (_, _, entry, table) = await SeedTableGraphAsync(db);

        // A resolved alert plus an open one may coexist for the same (table, entry)…
        var resolved = OpenAlert(table.Id, entry.Id);
        resolved.Resolve(DateTimeOffset.UtcNow);
        db.DiscrepancyAlerts.Add(resolved);
        db.DiscrepancyAlerts.Add(OpenAlert(table.Id, entry.Id));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        // …but a second open alert violates the partial unique index.
        await using var second = NewContext();
        second.DiscrepancyAlerts.Add(OpenAlert(table.Id, entry.Id));
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync(TestContext.Current.CancellationToken));
        var pg = Assert.IsType<PostgresException>(ex.InnerException);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, pg.SqlState);
    }

    /// <summary>A schema fixture: the alert is stored as it is, without the event a real opening announces.</summary>
    private static DiscrepancyAlert OpenAlert(Guid tableId, Guid entryId)
    {
        var alert = DiscrepancyAlert.Open(tableId, entryId, []);
        alert.ClearDomainEvents();
        return alert;
    }

    [Fact]
    public async Task TimestampsAreStampedOnInsertAndUpdate()
    {
        await using var db = NewContext();
        var before = DateTimeOffset.UtcNow;

        var competition = NewCompetition();
        db.Competitions.Add(competition);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.InRange(competition.CreatedAt, before, DateTimeOffset.UtcNow);
        Assert.Equal(competition.CreatedAt, competition.UpdatedAt);

        await Task.Delay(10, TestContext.Current.CancellationToken);
        competition.Update(new CompetitionDetails(
            "Renamed", competition.Venue, competition.StartDate, competition.EndDate, null, null, null, null, null));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.True(competition.UpdatedAt > competition.CreatedAt);
    }

    private static Competition NewCompetition() => OrganizationSeed.Competition(
        "Cata Norte 2026", "Bilbao", new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 2), "kc-organizer-1");

    private static Evaluation NewEvaluation(Guid tableId, Guid judgeId, Guid entryId,
        int aroma = 8, int appearance = 2, int flavor = 14, int mouthfeel = 3, int overall = 7)
    {
        var evaluation = new Evaluation(tableId, judgeId, entryId);
        evaluation.Submit(
            new EvaluationScores(aroma, appearance, flavor, mouthfeel, overall),
            new EvaluationComments(
                "Citrus and pine hop aroma, moderate intensity.",
                "Deep golden, persistent white head, brilliant.",
                "Balanced malt backbone with resinous hop finish.",
                "Medium body, lively carbonation, dry finish.",
                "A clean, well-executed example of the style."),
            null,
            null,
            [entryId],
            [],
            DateTimeOffset.UtcNow);
        return evaluation;
    }

    /// <summary>Seeds competition → style → participant → entry → judge → table (+membership/sample).</summary>
    private static async Task<(Competition Competition, Judge Judge, BeerEntry Entry, TastingTable Table)>
        SeedTableGraphAsync(TestDb db)
    {
        var competition = NewCompetition();

        var style = new BjcpStyle
        {
            Code = Guid.NewGuid().ToString("N")[..5],
            Name = "American IPA",
            CategoryNumber = "21",
            CategoryName = "IPA",
            DescriptionJson = "{}",
        };

        var participant = new Participant
        {
            CompetitionId = competition.Id,
            Name = "Brewer One",
            Email = $"brewer-{Guid.NewGuid():N}@example.test",
            KeycloakUserId = $"kc-{Guid.NewGuid():N}",
        };

        var entry = new BeerEntry
        {
            CompetitionId = competition.Id,
            ParticipantId = participant.Id,
            BeerName = "Hop Cannon",
            StyleCode = style.Code,
            BlindCode = Guid.NewGuid().ToString("N")[..8],
        };

        var judge = new Judge
        {
            CompetitionId = competition.Id,
            Email = $"judge-{Guid.NewGuid():N}@example.test",
            DisplayName = "Judge One",
            KeycloakUserId = $"kc-{Guid.NewGuid():N}",
        };

        var table = new TastingTable(competition.Id, $"Table {Guid.NewGuid().ToString("N")[..6]}");

        db.AddRange(competition, style, participant, entry, judge, table);
        db.Add(new TableJudge(table.Id, judge.Id));
        db.Add(new TableSample(table.Id, entry.Id, 1));
        await db.SaveChangesAsync();

        return (competition, judge, entry, table);
    }
}
