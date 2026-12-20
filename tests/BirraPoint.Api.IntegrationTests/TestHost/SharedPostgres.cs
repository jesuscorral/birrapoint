using System.Diagnostics;
using Npgsql;
using Testcontainers.PostgreSql;

namespace BirraPoint.Api.IntegrationTests.TestHost;

/// <summary>
/// The one PostgreSQL server of a test run. Every fixture takes its own database on it (<see cref="TestDatabase"/>), so
/// tests stay isolated per class while the container starts once instead of once per class. The container is started on
/// first use and removed at process exit (and by the Testcontainers resource reaper if the process is killed).
/// </summary>
internal static class SharedPostgres
{
    private const int MaxCreateRetries = 50;

    private const string TemplateDatabase = "birrapoint_template";

    private static readonly Lazy<Task<PostgreSqlContainer>> Container = new(StartAsync);

    // CREATE DATABASE ... TEMPLATE needs the template to have no session; one creation at a time keeps that simple.
    private static readonly SemaphoreSlim CreateGate = new(1, 1);

    private static readonly SemaphoreSlim TemplateGate = new(1, 1);

    private static bool _templateReady;

    /// <summary>Connection string of the server's maintenance database (<c>postgres</c>), for creating databases.</summary>
    public static async Task<string> AdminConnectionStringAsync() => (await Container.Value.ConfigureAwait(false)).GetConnectionString();

    /// <summary>A new empty database on the shared server; returns its connection string.</summary>
    public static async Task<string> CreateEmptyDatabaseAsync(string prefix)
    {
        var name = $"{prefix}_{Guid.NewGuid():N}";
        var admin = await AdminConnectionStringAsync().ConfigureAwait(false);
        await CreateAsync(admin, name, template: null).ConfigureAwait(false);
        return new NpgsqlConnectionStringBuilder(admin) { Database = name }.ConnectionString;
    }

    /// <summary>A new database with every migration and the BJCP seed applied, copied from a template migrated once.</summary>
    public static async Task<string> CreateMigratedDatabaseAsync(string prefix)
    {
        var admin = await AdminConnectionStringAsync().ConfigureAwait(false);
        await EnsureTemplateAsync(admin).ConfigureAwait(false);
        var name = $"{prefix}_{Guid.NewGuid():N}";
        await CreateAsync(admin, name, TemplateDatabase).ConfigureAwait(false);
        return new NpgsqlConnectionStringBuilder(admin) { Database = name }.ConnectionString;
    }

    public static async Task DropDatabaseAsync(string connectionString)
    {
        var database = new NpgsqlConnectionStringBuilder(connectionString).Database!;
        using (var pooled = new NpgsqlConnection(connectionString))
        {
            NpgsqlConnection.ClearPool(pooled);
        }

        try
        {
            var admin = await AdminConnectionStringAsync().ConfigureAwait(false);
            await using var connection = new NpgsqlConnection(admin);
            await connection.OpenAsync().ConfigureAwait(false);
#pragma warning disable CA2100 // Test-generated database name (a Guid), no user input.
            await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)", connection);
#pragma warning restore CA2100
            await drop.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Best effort: the container is discarded at the end of the run anyway.
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException)
#pragma warning restore CA1031
        {
            Debug.WriteLine($"Dropping {database} failed: {ex.Message}");
        }
    }

    private static async Task<PostgreSqlContainer> StartAsync()
    {
        var container = new PostgreSqlBuilder("postgres:16")
            // Many hosts (each with its own pool and transport connections) run in parallel; durability is irrelevant here.
            .WithCommand("-c", "max_connections=1000", "-c", "fsync=off", "-c", "synchronous_commit=off", "-c", "full_page_writes=off")
            .Build();
        await container.StartAsync().ConfigureAwait(false);

        // The messaging transport's role is cluster-wide while its schema is per database. Created by the first host that
        // starts, it would be raced for by hosts of different databases starting at once, so it exists before any does.
        await using (var connection = new NpgsqlConnection(container.GetConnectionString()))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            await using var command = new NpgsqlCommand("CREATE ROLE transport; GRANT transport TO postgres;", connection);
            await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
#pragma warning disable CA1031 // Best effort at shutdown.
            try
            {
                container.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Stopping the shared PostgreSQL failed: {ex.Message}");
            }
#pragma warning restore CA1031
        };
        return container;
    }

    private static async Task EnsureTemplateAsync(string admin)
    {
        if (Volatile.Read(ref _templateReady))
        {
            return;
        }

        await TemplateGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_templateReady)
            {
                return;
            }

            await CreateAsync(admin, TemplateDatabase, template: null).ConfigureAwait(false);
            var templateConnection = new NpgsqlConnectionStringBuilder(admin) { Database = TemplateDatabase }.ConnectionString;
            await TestDb.MigrateAsync(templateConnection).ConfigureAwait(false);
            using (var pooled = new NpgsqlConnection(templateConnection))
            {
                NpgsqlConnection.ClearPool(pooled);
            }

            Volatile.Write(ref _templateReady, true);
        }
        finally
        {
            TemplateGate.Release();
        }
    }

    private static async Task CreateAsync(string admin, string name, string? template)
    {
        await CreateGate.WaitAsync().ConfigureAwait(false);
        try
        {
            for (var attempt = 0; attempt <= MaxCreateRetries; attempt++)
            {
                try
                {
                    await using var connection = new NpgsqlConnection(admin);
                    await connection.OpenAsync().ConfigureAwait(false);
#pragma warning disable CA2100 // Test-generated names, no user input.
                    var sql = template is null ? $"CREATE DATABASE \"{name}\"" : $"CREATE DATABASE \"{name}\" TEMPLATE \"{template}\"";
                    await using var create = new NpgsqlCommand(sql, connection);
#pragma warning restore CA2100
                    await create.ExecuteNonQueryAsync().ConfigureAwait(false);
                    return;
                }
                // 55006: the template's last pooled session is still closing.
                catch (PostgresException ex) when (ex.SqlState == "55006" && attempt < MaxCreateRetries)
                {
                    await Task.Delay(100).ConfigureAwait(false);
                }
            }

            throw new InvalidOperationException($"Database {name} could not be created.");
        }
        finally
        {
            CreateGate.Release();
        }
    }
}

/// <summary>
/// One database on the <see cref="SharedPostgres"/> server, shaped like the Testcontainers API the fixtures used before
/// (<c>StartAsync</c> / <c>GetConnectionString</c> / <c>DisposeAsync</c>). Empty by default; <c>migrated</c> starts it from a
/// template with every migration applied. Disposing drops the database.
/// </summary>
internal sealed class TestDatabase(bool migrated = false) : IAsyncDisposable
{
    private string? _connectionString;

    public async Task StartAsync() =>
        _connectionString = migrated
            ? await SharedPostgres.CreateMigratedDatabaseAsync("t").ConfigureAwait(false)
            : await SharedPostgres.CreateEmptyDatabaseAsync("e").ConfigureAwait(false);

    public string GetConnectionString() =>
        _connectionString ?? throw new InvalidOperationException("The database is not started.");

    public async ValueTask DisposeAsync()
    {
        if (_connectionString is not null)
        {
            await SharedPostgres.DropDatabaseAsync(_connectionString).ConfigureAwait(false);
            _connectionString = null;
        }
    }
}
