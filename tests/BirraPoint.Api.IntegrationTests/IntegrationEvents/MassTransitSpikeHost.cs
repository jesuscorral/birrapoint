// CA1515: MassTransit emits the bus instance type with Reflection.Emit in a dynamic assembly, which cannot implement an internal bus interface (TypeLoadException), so the bus markers are public.
// CA1812: contexts, consumers, messages and interceptors are created by the DI container and MassTransit, never with new.
#pragma warning disable CA1812, CA1515
using System.Collections.Concurrent;
using System.Data.Common;
using System.Runtime.CompilerServices;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Common.Persistence;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Testcontainers.PostgreSql;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

// Test-only rig for the MassTransit 8.5.12 spike (R-108-2, R-108-4, R-108-5): a minimal generic host with three
// module-like contexts that share one scoped connection through the production unit-of-work interceptors (FR-096),
// one default bus (the verified topology; one typed bus per module, MultiBus, only for the negative findings on the
// PostgreSQL SQL transport), and consumers that expose what the library does on our persistence conventions. Nothing here is production code.

/// <summary>Bus of the publishing module A (typed bus, MultiBus negative findings only).</summary>
public interface IBusA : IBus;

/// <summary>Bus of the module B (typed bus, MultiBus negative findings only).</summary>
public interface IBusB : IBus;

internal sealed class SpikeThing
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;
}

internal sealed class ContextA(DbContextOptions<ContextA> options, SharedTransaction shared)
    : BirraPointDbContext(options, "spike_a", shared)
{
    public DbSet<SpikeThing> Things => Set<SpikeThing>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        SpikeModel.Configure(modelBuilder);
    }
}

internal sealed class ContextB(DbContextOptions<ContextB> options, SharedTransaction shared)
    : BirraPointDbContext(options, "spike_b", shared)
{
    public DbSet<SpikeThing> Things => Set<SpikeThing>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        SpikeModel.Configure(modelBuilder);
    }
}

internal static class SpikeModel
{
    public static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SpikeThing>(e =>
        {
            e.ToTable("things");
            e.HasKey(x => x.Id);
        });
        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();
    }
}

internal sealed record SpikeMessage(Guid Id, string Value);

internal sealed record OtherMessage(Guid Id);

internal sealed record AlwaysFailsMessage(Guid Id);

internal sealed record IdleMessage(Guid Id);

/// <summary>What a consumer saw of the scope's unit of work while it ran (inside the consumer outbox transaction).</summary>
internal sealed record ConsumerView(
    Guid MessageId,
    bool ConnectionIsScopeConnection,
    bool TransactionOpenOnSharedTransaction,
    bool ContextHasTransaction,
    int ScopeId,
    DateTimeOffset At,
    string TransactionIsolation);

internal sealed record ProbeEvent(string Kind, string Detail, DateTimeOffset At);

/// <summary>Thread-safe sink the consumers and interceptors write to.</summary>
internal sealed class SpikeProbe
{
    private readonly ConcurrentQueue<ProbeEvent> _events = new();

    public ConcurrentQueue<ConsumerView> Views { get; } = new();

    public ConcurrentDictionary<Guid, int> Attempts { get; } = new();

    public ConcurrentDictionary<Guid, DateTimeOffset> Consumed { get; } = new();

    public IReadOnlyList<ProbeEvent> Events => [.. _events];

    private readonly ConditionalWeakTable<object, object> _ids = new();
    private int _nextId;

    /// <summary>Stable small id of a scoped object. Npgsql reuses one NpgsqlTransaction instance per connection, so the
    /// scope's <see cref="SharedTransaction"/> identifies a unit of work, not the transaction object.</summary>
    public int IdOf(object instance) => (int)_ids.GetValue(instance, _ => Interlocked.Increment(ref _nextId));

    public void Record(string kind, string detail = "") => _events.Enqueue(new ProbeEvent(kind, detail, DateTimeOffset.UtcNow));

    public int Count(string kind) => _events.Count(e => e.Kind == kind);
}

/// <summary>Stand-in for the after-commit hook of the realtime pushes: observes the transaction events after the
/// shared-transaction interceptor (registered first) handled them.</summary>
internal sealed class AfterCommitProbeInterceptor(SharedTransaction shared, SpikeProbe probe) : DbTransactionInterceptor
{
    public override Task TransactionCommittedAsync(
        DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        probe.Record("commit", $"scope={probe.IdOf(shared)}|sharedCleared={shared.Current is null}|ctx={eventData.Context?.GetType().Name}");
        return base.TransactionCommittedAsync(transaction, eventData, cancellationToken);
    }

    public override ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection, TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
    {
        probe.Record("started", $"scope={probe.IdOf(shared)}|ctx={eventData.Context?.GetType().Name}");
        return base.TransactionStartedAsync(connection, eventData, result, cancellationToken);
    }

    public override ValueTask<DbTransaction> TransactionUsedAsync(
        DbConnection connection, TransactionEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
    {
        probe.Record("used", $"scope={probe.IdOf(shared)}|ctx={eventData.Context?.GetType().Name}");
        return base.TransactionUsedAsync(connection, eventData, result, cancellationToken);
    }

    public override Task TransactionRolledBackAsync(
        DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        probe.Record("rollback", $"scope={probe.IdOf(shared)}|ctx={eventData.Context?.GetType().Name}");
        return base.TransactionRolledBackAsync(transaction, eventData, cancellationToken);
    }

    public override Task TransactionFailedAsync(
        DbTransaction transaction, TransactionErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        probe.Record("failed", $"scope={probe.IdOf(shared)}");
        return base.TransactionFailedAsync(transaction, eventData, cancellationToken);
    }
}

/// <summary>Consumer of the module B messages: writes a <see cref="SpikeThing"/> through its context and reports what it saw.</summary>
internal sealed class RecordingConsumer(ContextB db, NpgsqlConnection scopeConnection, SharedTransaction shared, SpikeProbe probe)
    : IConsumer<SpikeMessage>
{
    public async Task Consume(ConsumeContext<SpikeMessage> context)
    {
        var messageId = context.MessageId ?? Guid.Empty;
        probe.Attempts.AddOrUpdate(context.Message.Id, 1, (_, n) => n + 1);

        db.Things.Add(new SpikeThing { Id = Guid.NewGuid(), Name = context.Message.Value });
        await db.SaveChangesAsync(context.CancellationToken);

        var current = shared.Current;
        probe.Views.Enqueue(new ConsumerView(
            messageId,
            ReferenceEquals(db.Database.GetDbConnection(), scopeConnection),
            current is not null,
            db.Database.CurrentTransaction is not null,
            probe.IdOf(shared),
            DateTimeOffset.UtcNow,
            (await db.Database.SqlQueryRaw<string>("SHOW transaction_isolation").ToListAsync(context.CancellationToken))[0]));

        if (string.Equals(context.Message.Value, "boom", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("boom");
        }

        probe.Consumed[context.Message.Id] = DateTimeOffset.UtcNow;
    }
}

internal sealed class AlwaysFailingConsumer(SpikeProbe probe) : IConsumer<AlwaysFailsMessage>
{
    public Task Consume(ConsumeContext<AlwaysFailsMessage> context)
    {
        probe.Attempts.AddOrUpdate(context.Message.Id, 1, (_, n) => n + 1);
        probe.Record("attempt", context.Message.Id.ToString());
        throw new InvalidOperationException("always fails");
    }
}

internal sealed class OtherConsumer(SpikeProbe probe) : IConsumer<OtherMessage>
{
    public Task Consume(ConsumeContext<OtherMessage> context)
    {
        probe.Consumed[context.Message.Id] = DateTimeOffset.UtcNow;
        return Task.CompletedTask;
    }
}

/// <summary>Consumer used by the idle measurement (inbox only, no writes).</summary>
internal sealed class IdleConsumer(SpikeProbe probe) : IConsumer<IdleMessage>
{
    public Task Consume(ConsumeContext<IdleMessage> context)
    {
        probe.Consumed[context.Message.Id] = DateTimeOffset.UtcNow;
        return Task.CompletedTask;
    }
}

/// <summary>Tunables of the spike host. Defaults are the library's.</summary>
internal sealed record SpikeSettings
{
    public bool DeliveryServiceOnA { get; init; } = true;

    /// <summary><c>true</c>: one typed bus per module (R-108-2 as first decided). <c>false</c>: one default bus whose
    /// bus outbox and consumer inbox live in <see cref="ContextA"/>, the shared messaging context.</summary>
    public bool MultiBus { get; init; }

    public int RetryLimit { get; init; } = 5;

    public TimeSpan RetryMin { get; init; } = TimeSpan.FromMilliseconds(100);

    public TimeSpan RetryMax { get; init; } = TimeSpan.FromSeconds(1);

    public TimeSpan RetryDelta { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary><c>null</c> keeps the library default.</summary>
    public TimeSpan? PollingInterval { get; init; }

    /// <summary>Outbox delivery and inbox cleanup query delay; <c>null</c> keeps the library default.</summary>
    public TimeSpan? OutboxQueryDelay { get; init; }

    public TimeSpan? MaintenanceInterval { get; init; }

    public TimeSpan? QueueCleanupInterval { get; init; }

    public bool DisableMaintenance { get; init; }

    public bool DisableInboxCleanup { get; init; }
}

/// <summary>A started spike host over one database of the shared PostgreSQL container.</summary>
internal sealed class SpikeHost : IAsyncDisposable
{
    private SpikeHost(IHost host, SpikeProbe probe, string connectionString, string database)
    {
        Host = host;
        Probe = probe;
        ConnectionString = connectionString;
        Database = database;
    }

    public IHost Host { get; }

    public SpikeProbe Probe { get; }

    /// <summary>Application connection string of this host's database.</summary>
    public string ConnectionString { get; }

    public string Database { get; }

    public IServiceProvider Services => Host.Services;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
        Justification = "Test-only: the database name is a generated GUID.")]
    public static async Task<SpikeHost> StartAsync(string adminConnectionString, SpikeSettings? settings = null)
    {
        settings ??= new SpikeSettings();
        var database = $"spike_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(adminConnectionString))
        {
            await admin.OpenAsync(TestContext.Current.CancellationToken);
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{database}\"", admin);
            await create.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        var csb = new NpgsqlConnectionStringBuilder(adminConnectionString) { Database = database };
        var connectionString = csb.ConnectionString;
        await using (var statements = new NpgsqlConnection(connectionString))
        {
            await statements.OpenAsync(TestContext.Current.CancellationToken);
            await using var extension = new NpgsqlCommand("CREATE EXTENSION IF NOT EXISTS pg_stat_statements", statements);
            await extension.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        var probe = new SpikeProbe();

        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Configuration["ConnectionStrings:db"] = connectionString;
        ConfigureServices(builder.Services, csb, probe, settings);

        var host = builder.Build();
        try
        {
            await CreateTablesAsync(host.Services);
            await host.StartAsync(TestContext.Current.CancellationToken);
        }
        catch
        {
            host.Dispose();
            throw;
        }

        return new SpikeHost(host, probe, connectionString, database);
    }

    public async ValueTask DisposeAsync()
    {
        await Host.StopAsync(CancellationToken.None);
        Host.Dispose();
    }

    private static void ConfigureServices(IServiceCollection services, NpgsqlConnectionStringBuilder csb, SpikeProbe probe, SpikeSettings s)
    {
        services.AddSingleton(probe);
        services.AddBirraPointPersistence();
        services.AddScoped<AfterCommitProbeInterceptor>();
        AddContext<ContextA>(services);
        AddContext<ContextB>(services);

        services.AddOptions<SqlTransportOptions>().Configure(o =>
        {
            o.Host = csb.Host;
            o.Port = csb.Port;
            o.Database = csb.Database;
            o.Schema = "transport";
            o.Role = "transport";
            o.Username = "transport_user";
            o.Password = "Spike-Test-1";
            o.AdminUsername = csb.Username;
            o.AdminPassword = csb.Password;
            o.DisableMaintenance = s.DisableMaintenance;
        });
        // Without WaitUntilStarted the host reports started before the receive endpoints (and their topic bindings) exist.
        services.Configure<MassTransitHostOptions>(o => o.WaitUntilStarted = true);
        services.AddPostgresMigrationHostedService(o =>
        {
            o.CreateDatabase = false;
            o.CreateInfrastructure = true;
        });

        if (!s.MultiBus)
        {
            services.AddMassTransit(x =>
            {
                x.AddEntityFrameworkOutbox<ContextA>(o =>
                {
                    o.UsePostgres();
                    ConfigureOutbox(o, s);
                    o.UseBusOutbox(bo =>
                    {
                        if (!s.DeliveryServiceOnA)
                        {
                            bo.DisableDeliveryService();
                        }
                    });
                });
                x.AddConsumer<RecordingConsumer>();
                x.AddConsumer<AlwaysFailingConsumer>();
                x.AddConsumer<OtherConsumer>();
                x.AddConsumer<IdleConsumer>();
                x.AddConfigureEndpointsCallback((ctx, _, cfg) =>
                {
                    cfg.UseMessageRetry(r => r.Exponential(s.RetryLimit, s.RetryMin, s.RetryMax, s.RetryDelta));
                    cfg.UseEntityFrameworkOutbox<ContextA>(ctx);
                });
                x.AddSqlConfigureEndpointsCallback((_, _, e) => ConfigurePolling(e, s));
                x.UsingPostgres((ctx, cfg) => ConfigureTransport(ctx, cfg, s));
            });
            return;
        }

        services.AddMassTransit<IBusA>(x =>
        {
            x.AddEntityFrameworkOutbox<ContextA>(o =>
            {
                o.UsePostgres();
                ConfigureOutbox(o, s);
                o.UseBusOutbox(bo =>
                {
                    if (!s.DeliveryServiceOnA)
                    {
                        bo.DisableDeliveryService();
                    }
                });
            });
            x.UsingPostgres((ctx, cfg) => ConfigureTransport(ctx, cfg, s));
        });

        services.AddMassTransit<IBusB>(x =>
        {
            x.AddEntityFrameworkOutbox<ContextB>(o =>
            {
                o.UsePostgres();
                ConfigureOutbox(o, s);
                o.UseBusOutbox(bo =>
                {
                    if (!s.DeliveryServiceOnA)
                    {
                        bo.DisableDeliveryService();
                    }
                });
            });
            x.AddConsumer<RecordingConsumer>();
            x.AddConsumer<AlwaysFailingConsumer>();
            x.AddConsumer<OtherConsumer>();
            x.AddConfigureEndpointsCallback((ctx, _, cfg) =>
            {
                cfg.UseMessageRetry(r => r.Exponential(s.RetryLimit, s.RetryMin, s.RetryMax, s.RetryDelta));
                cfg.UseEntityFrameworkOutbox<ContextB>(ctx);
            });
            x.AddSqlConfigureEndpointsCallback((_, _, e) => ConfigurePolling(e, s));
            x.UsingPostgres((ctx, cfg) => ConfigureTransport(ctx, cfg, s));
        });
    }

    private static void ConfigureOutbox(IEntityFrameworkOutboxConfigurator o, SpikeSettings s)
    {
        // R-108-3: consumers run the outbox transaction at Read Committed, not the library's Serializable default.
        o.IsolationLevel = System.Data.IsolationLevel.ReadCommitted;
        if (s.OutboxQueryDelay is { } delay)
        {
            o.QueryDelay = delay;
        }

        if (s.DisableInboxCleanup)
        {
            o.DisableInboxCleanupService();
        }
    }

    private static void ConfigurePolling(ISqlReceiveEndpointConfigurator endpoint, SpikeSettings s)
    {
        if (s.PollingInterval is { } polling)
        {
            endpoint.PollingInterval = polling;
        }
    }

    private static void ConfigureTransport(IBusRegistrationContext ctx, ISqlBusFactoryConfigurator cfg, SpikeSettings s)
    {
        if (s.MaintenanceInterval is not null || s.QueueCleanupInterval is not null)
        {
            cfg.UsePostgres(ctx, h =>
            {
                if (s.MaintenanceInterval is { } maintenance)
                {
                    h.MaintenanceInterval = maintenance;
                }

                if (s.QueueCleanupInterval is { } cleanup)
                {
                    h.QueueCleanupInterval = cleanup;
                }
            });
        }

        cfg.ConfigureEndpoints(ctx);
    }

    private static void AddContext<TContext>(IServiceCollection services)
        where TContext : BirraPointDbContext
    {
        services.AddDbContext<TContext>((sp, options) => options
            .UseNpgsql(sp.GetRequiredService<NpgsqlConnection>())
            .AddInterceptors(
                sp.GetRequiredService<SharedTransactionInterceptor>(),
                sp.GetRequiredService<UnitOfWorkSaveChangesInterceptor>(),
                sp.GetRequiredService<AfterCommitProbeInterceptor>()));
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
        Justification = "Test-only: the script is generated by EF from the test model.")]
    private static async Task CreateTablesAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        foreach (var context in new DbContext[]
        {
            scope.ServiceProvider.GetRequiredService<ContextA>(),
            scope.ServiceProvider.GetRequiredService<ContextB>(),
        })
        {
            await context.Database.ExecuteSqlRawAsync(context.Database.GenerateCreateScript(), TestContext.Current.CancellationToken);
        }
    }
}

/// <summary>The run's shared PostgreSQL server for a test class; each spike host creates its own database on it.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal",
    Justification = "xUnit requires fixtures used in public test-class constructors (IClassFixture<T>) to be public.")]
public class SpikePostgresFixture : IAsyncLifetime
{
    private string? _adminConnectionString;

    public virtual string AdminConnectionString => _adminConnectionString ?? throw new InvalidOperationException("The fixture is not initialized.");

    public virtual async ValueTask InitializeAsync() => _adminConnectionString = await SharedPostgres.AdminConnectionStringAsync();

    public virtual ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }
}

/// <summary>Fixture of the opt-in measurement: starts no container unless the measurement is enabled, so the
/// always-skipped test costs nothing in CI. It keeps a container of its own because the measurement needs the statistics
/// extension preloaded, a server setting the shared server does not carry.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal",
    Justification = "xUnit requires fixtures used in public test-class constructors (IClassFixture<T>) to be public.")]
public sealed class MeasurementPostgresFixture : SpikePostgresFixture
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16")
        .WithCommand("-c", "shared_preload_libraries=pg_stat_statements", "-c", "pg_stat_statements.track=all", "-c", "max_connections=200")
        .Build();

    private bool _started;

    public override string AdminConnectionString => _container.GetConnectionString();

    public override async ValueTask InitializeAsync()
    {
        if (MeasurementGate.Enabled)
        {
            await _container.StartAsync();
            _started = true;
        }
    }

    public override async ValueTask DisposeAsync()
    {
        if (_started)
        {
            await _container.DisposeAsync();
        }

        await base.DisposeAsync();
    }
}

/// <summary>Raw SQL helpers for the spike assertions (fixed constants only).</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
    Justification = "Test-only helper: SQL text is fixed by the calling tests, never input.")]
internal static class SpikeDb
{
    public static async Task<long> CountAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken), System.Globalization.CultureInfo.InvariantCulture);
    }

    public static async Task<IReadOnlyList<string>> RowsAsync(string connectionString, string sql)
    {
        var rows = new List<string>();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            var cols = new string[reader.FieldCount];
            for (var i = 0; i < cols.Length; i++)
            {
                cols[i] = Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture) ?? "null";
            }

            rows.Add(string.Join('|', cols));
        }

        return rows;
    }
}
