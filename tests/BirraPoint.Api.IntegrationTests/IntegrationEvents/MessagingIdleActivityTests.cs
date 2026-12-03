using System.Diagnostics;
using System.Globalization;
using System.Text;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

/// <summary>Opt-in gate of the measurement: only <c>BIRRAPOINT_MEASURE=1</c> runs it; CI never sets it.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal",
    Justification = "xUnit resolves SkipType on a public type.")]
public static class MeasurementGate
{
    public static bool Enabled => string.Equals(Environment.GetEnvironmentVariable("BIRRAPOINT_MEASURE"), "1", StringComparison.Ordinal);
}

/// <summary>
/// Idle-activity measurement of MassTransit 8.5.12 on the PostgreSQL transport and the EF outbox (R-108-4, FR-129,
/// SC-045): how many statements per minute an idle host sends under candidate settings, whether a <c>LISTEN</c>
/// connection is held, the longest gap between statements (Neon suspends compute after 5 minutes without a query),
/// and the commit to consume latency at those settings. Excluded from normal runs: it needs
/// <c>BIRRAPOINT_MEASURE=1</c> and takes minutes. <c>BIRRAPOINT_MEASURE_MINUTES</c> (default 15) is the idle window per
/// scenario, <c>BIRRAPOINT_MEASURE_SCENARIOS</c> a comma separated subset of scenario names, and
/// <c>BIRRAPOINT_MEASURE_OUT</c> the report file (default: temp directory).
/// </summary>
[Trait("Category", "Measurement")]
public sealed class MessagingIdleActivityTests(MeasurementPostgresFixture postgres) : IClassFixture<MeasurementPostgresFixture>
{
    private static readonly TimeSpan Warmup = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Ten = TimeSpan.FromMinutes(10);

    private static readonly (string Name, SpikeSettings Settings)[] Scenarios =
    [
        ("defaults", new SpikeSettings()),
        (
            "poll-and-delay-30s",
            new SpikeSettings
            {
                PollingInterval = TimeSpan.FromSeconds(30),
                OutboxQueryDelay = TimeSpan.FromSeconds(30),
            }
        ),
        (
            "everything-10min",
            new SpikeSettings
            {
                PollingInterval = Ten,
                OutboxQueryDelay = Ten,
                MaintenanceInterval = Ten,
                QueueCleanupInterval = Ten,
            }
        ),
        (
            "maintenance-and-inbox-cleanup-off",
            new SpikeSettings
            {
                PollingInterval = Ten,
                OutboxQueryDelay = Ten,
                DisableMaintenance = true,
                DisableInboxCleanup = true,
            }
        ),
    ];

    [Fact(Skip = "Measurement: set BIRRAPOINT_MEASURE=1 to run", SkipUnless = nameof(MeasurementGate.Enabled), SkipType = typeof(MeasurementGate))]
    public async Task IdleHostStatementRateAndLatencyUnderCandidateSettings()
    {
        var minutes = double.Parse(Environment.GetEnvironmentVariable("BIRRAPOINT_MEASURE_MINUTES") ?? "15", CultureInfo.InvariantCulture);
        var wanted = Environment.GetEnvironmentVariable("BIRRAPOINT_MEASURE_SCENARIOS")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var report = new StringBuilder();
        report.AppendLine(CultureInfo.InvariantCulture, $"idle window per scenario: {minutes} min, warm-up {Warmup.TotalSeconds:F0} s");

        foreach (var (name, settings) in Scenarios)
        {
            if (wanted is not null && !wanted.Contains(name, StringComparer.Ordinal))
            {
                continue;
            }

            report.AppendLine();
            report.AppendLine(CultureInfo.InvariantCulture, $"=== scenario {name} ===");
            await MeasureAsync(report, settings, TimeSpan.FromMinutes(minutes));
            Write(report);
        }

        Assert.Contains("scenario", report.ToString(), StringComparison.Ordinal);
    }

    private static void Write(StringBuilder report)
    {
        var path = Environment.GetEnvironmentVariable("BIRRAPOINT_MEASURE_OUT")
            ?? Path.Combine(Path.GetTempPath(), "birrapoint-messaging-idle.txt");
        File.WriteAllText(path, report.ToString());
    }

    private async Task MeasureAsync(StringBuilder report, SpikeSettings settings, TimeSpan window)
    {
        await using var host = await SpikeHost.StartAsync(postgres.AdminConnectionString, settings);
        await Task.Delay(Warmup, TestContext.Current.CancellationToken);

        await using var sampler = new NpgsqlConnection(host.ConnectionString);
        await sampler.OpenAsync(TestContext.Current.CancellationToken);
        await ExecuteAsync(sampler, "SELECT pg_stat_statements_reset()");

        var changes = new List<double>();
        var listeners = 0;
        var maxConnections = 0;
        var lastTotal = await TotalCallsAsync(sampler, host.Database);
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < window)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
            var total = await TotalCallsAsync(sampler, host.Database);
            if (total != lastTotal)
            {
                changes.Add(clock.Elapsed.TotalSeconds);
                lastTotal = total;
            }

            var sessions = await SessionsAsync(sampler, host.Database);
            maxConnections = Math.Max(maxConnections, sessions.Count);
            listeners = Math.Max(listeners, sessions.Count(q => q.StartsWith("LISTEN", StringComparison.OrdinalIgnoreCase)));
        }

        var elapsedMinutes = clock.Elapsed.TotalMinutes;
        var stats = await StatementsAsync(sampler, host.Database);
        var perSource = stats.GroupBy(s => Classify(s.Query)).OrderByDescending(g => g.Sum(s => s.Calls)).ToList();

        var points = new List<double> { 0 };
        points.AddRange(changes);
        points.Add(clock.Elapsed.TotalSeconds);
        var longestGap = points.Zip(points.Skip(1), (a, b) => b - a).Max();

        report.AppendLine(CultureInfo.InvariantCulture, $"observed {elapsedMinutes:F1} min; total statements {stats.Sum(s => s.Calls)} = {stats.Sum(s => s.Calls) / elapsedMinutes:F2}/min");
        foreach (var group in perSource)
        {
            report.AppendLine(CultureInfo.InvariantCulture, $"  {group.Key,-22} {group.Sum(s => s.Calls),6} calls  {group.Sum(s => s.Calls) / elapsedMinutes,7:F2}/min");
        }

        report.AppendLine(CultureInfo.InvariantCulture, $"longest gap between statements: {longestGap:F0} s (resolution 1 s); gaps >= 300 s: {points.Zip(points.Skip(1), (a, b) => b - a).Count(g => g >= 300)}");
        report.AppendLine(CultureInfo.InvariantCulture, $"max sessions on the database: {maxConnections}; sessions whose last statement is LISTEN: {listeners}");
        foreach (var s in stats.OrderByDescending(x => x.Calls).Take(8))
        {
            var text = string.Join(' ', s.Query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            report.AppendLine(CultureInfo.InvariantCulture, $"    {s.Calls,5}x [{Classify(s.Query)}] {text[..Math.Min(110, text.Length)]}");
        }

        await LatencyAsync(report, host);
    }

    /// <summary>Commit to consume latency: the scope commits an outbox row (through a save of another context, as in the
    /// handlers) and the consumer stamps its arrival.</summary>
    private static async Task LatencyAsync(StringBuilder report, SpikeHost host)
    {
        var samples = new List<double>();
        var timeout = TimeSpan.FromSeconds(30);
        for (var i = 0; i < 10; i++)
        {
            var id = Guid.NewGuid();
            DateTimeOffset committed;
            await using (var scope = host.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<IPublishEndpoint>().Publish(new IdleMessage(id), TestContext.Current.CancellationToken);
                var b = scope.ServiceProvider.GetRequiredService<ContextB>();
                b.Things.Add(new SpikeThing { Id = Guid.NewGuid(), Name = "latency" });
                await b.SaveChangesAsync(TestContext.Current.CancellationToken);
                committed = DateTimeOffset.UtcNow;
            }

            var deadline = Stopwatch.StartNew();
            while (!host.Probe.Consumed.ContainsKey(id) && deadline.Elapsed < timeout)
            {
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }

            samples.Add(host.Probe.Consumed.TryGetValue(id, out var at) ? (at - committed).TotalMilliseconds : double.PositiveInfinity);
            await Task.Delay(1500, TestContext.Current.CancellationToken);
        }

        samples.Sort();
        var shown = string.Join(", ", samples.Select(s => double.IsInfinity(s) ? $">{timeout.TotalSeconds:F0}s" : s.ToString("F0", CultureInfo.InvariantCulture)));
        report.AppendLine(CultureInfo.InvariantCulture, $"commit->consume latency ms (10 publishes, sorted): {shown}");
    }

    private static string Classify(string query)
    {
        if (query.Contains("OutboxMessage", StringComparison.Ordinal) || query.Contains("OutboxState", StringComparison.Ordinal))
        {
            return "outbox delivery";
        }

        if (query.Contains("InboxState", StringComparison.Ordinal))
        {
            return "inbox";
        }

        if (query.Contains("fetch_messages", StringComparison.OrdinalIgnoreCase) || query.Contains("fetch_message", StringComparison.OrdinalIgnoreCase)
            || query.Contains("lock_message", StringComparison.OrdinalIgnoreCase) || query.Contains("receive", StringComparison.OrdinalIgnoreCase))
        {
            return "transport receive poll";
        }

        if (query.Contains("maintain", StringComparison.OrdinalIgnoreCase) || query.Contains("metric", StringComparison.OrdinalIgnoreCase)
            || query.Contains("purge", StringComparison.OrdinalIgnoreCase) || query.Contains("cleanup", StringComparison.OrdinalIgnoreCase))
        {
            return "transport maintenance";
        }

        if (query.StartsWith("LISTEN", StringComparison.OrdinalIgnoreCase))
        {
            return "LISTEN";
        }

        return "other";
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
        Justification = "Fixed statements, database name passed as a parameter.")]
    private static async Task<long> TotalCallsAsync(NpgsqlConnection connection, string database)
    {
        await using var command = new NpgsqlCommand(
            "SELECT coalesce(sum(calls), 0)::bigint FROM pg_stat_statements s JOIN pg_database d ON d.oid = s.dbid " +
            "WHERE d.datname = @db AND s.query NOT LIKE '%pg_stat_statements%' AND s.query NOT LIKE '%pg_stat_activity%'", connection);
        command.Parameters.AddWithValue("db", database);
        return (long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    private static async Task<List<string>> SessionsAsync(NpgsqlConnection connection, string database)
    {
        var rows = new List<string>();
        await using var command = new NpgsqlCommand(
            "SELECT coalesce(query, '') FROM pg_stat_activity WHERE datname = @db AND pid <> pg_backend_pid() AND backend_type = 'client backend'", connection);
        command.Parameters.AddWithValue("db", database);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }

    private sealed record Statement(string Query, long Calls);

    private static async Task<List<Statement>> StatementsAsync(NpgsqlConnection connection, string database)
    {
        var rows = new List<Statement>();
        await using var command = new NpgsqlCommand(
            "SELECT s.query, s.calls FROM pg_stat_statements s JOIN pg_database d ON d.oid = s.dbid " +
            "WHERE d.datname = @db AND s.query NOT LIKE '%pg_stat_statements%' AND s.query NOT LIKE '%pg_stat_activity%'", connection);
        command.Parameters.AddWithValue("db", database);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            rows.Add(new Statement(reader.GetString(0), reader.GetInt64(1)));
        }

        return rows;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
        Justification = "Fixed statements.")]
    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }
}
