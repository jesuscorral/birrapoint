using BirraPoint.Common.Messaging;
using MassTransit;
using MassTransit.SqlTransport;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace BirraPoint.Api.UnitTests.Common.Messaging;

/// <summary>Transport schema creation retries while the database is unreachable and gives up on errors waiting cannot cure,
/// without ever stopping the host (R-108-3).</summary>
public sealed class TransportInfrastructureHostedServiceTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);

    private sealed class FakeMigrator(params Exception?[] outcomes) : ISqlTransportDatabaseMigrator
    {
        private int _calls;

        public int SchemaCalls => _calls;

        public int InfrastructureCalls { get; private set; }

        public TaskCompletionSource Retried { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Created { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task CreateDatabase(SqlTransportOptions options, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task DeleteDatabase(SqlTransportOptions options, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task CreateSchemaIfNotExist(SqlTransportOptions options, CancellationToken cancellationToken = default)
        {
            var index = Interlocked.Increment(ref _calls) - 1;
            if (index >= 1)
            {
                Retried.TrySetResult();
            }

            var outcome = index < outcomes.Length ? outcomes[index] : null;
            return outcome is null ? Task.CompletedTask : Task.FromException(outcome);
        }

        public Task CreateInfrastructure(SqlTransportOptions options, CancellationToken cancellationToken = default)
        {
            InfrastructureCalls++;
            Created.TrySetResult();
            return Task.CompletedTask;
        }
    }

    private sealed class BlockingMigrator : ISqlTransportDatabaseMigrator
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task CreateDatabase(SqlTransportOptions options, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task DeleteDatabase(SqlTransportOptions options, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task CreateInfrastructure(SqlTransportOptions options, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public async Task CreateSchemaIfNotExist(SqlTransportOptions options, CancellationToken cancellationToken = default)
        {
            Entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
    }

    private sealed class ListLogger : ILogger<TransportInfrastructureHostedService>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Entries)
            {
                Entries.Add((logLevel, formatter(state, exception)));
            }
        }
    }

    private static TransportInfrastructureHostedService Create(ISqlTransportDatabaseMigrator migrator, ListLogger logger) =>
        new(migrator, Options.Create(new SqlTransportOptions()), logger)
        {
            InitialDelay = TimeSpan.FromMilliseconds(1),
            MaxDelay = TimeSpan.FromMilliseconds(5),
        };

    private static PostgresException Postgres(string sqlState) =>
        new("boom", "ERROR", "ERROR", sqlState) { };

    [Fact]
    public async Task WithAHealthyDatabaseTheInfrastructureExistsWhenStartReturns()
    {
        var migrator = new FakeMigrator();
        using var service = Create(migrator, new ListLogger());

        await service.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, migrator.InfrastructureCalls);
        await service.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task TransientFailuresAreRetriedUntilTheInfrastructureIsCreated()
    {
        var migrator = new FakeMigrator(new NpgsqlException("down", new System.Net.Sockets.SocketException()), new TimeoutException(), null);
        var logger = new ListLogger();
        using var service = Create(migrator, logger);

        await service.StartAsync(TestContext.Current.CancellationToken);
        await migrator.Created.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
        await service.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(3, migrator.SchemaCalls);
        Assert.Equal(1, migrator.InfrastructureCalls);
        Assert.Equal(2, logger.Entries.Count(e => e.Level == LogLevel.Warning));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Information);
    }

    [Fact]
    public async Task ARejectionTheDatabaseWillNotCureIsLoggedOnceWithItsSqlStateAndNotRetried()
    {
        var migrator = new FakeMigrator(Postgres("42501"));
        var logger = new ListLogger();
        using var service = Create(migrator, logger);

        await service.StartAsync(TestContext.Current.CancellationToken);
        Assert.Null(service.ExecuteTask);
        Assert.Equal(1, migrator.SchemaCalls);
        Assert.Equal(0, migrator.InfrastructureCalls);
        var error = Assert.Single(logger.Entries, e => e.Level == LogLevel.Error);
        Assert.Contains("42501", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancellingTheStartupEndsTheAttemptWithoutAnError()
    {
        var migrator = new BlockingMigrator();
        var logger = new ListLogger();
        using var service = Create(migrator, logger);
        using var cts = new CancellationTokenSource();

        var start = service.StartAsync(cts.Token);
        await migrator.Entered.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
        await cts.CancelAsync();
        await start.WaitAsync(Wait, TestContext.Current.CancellationToken);

        Assert.DoesNotContain(logger.Entries, e => e.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task StoppingTheHostEndsTheRetryLoop()
    {
        var migrator = new FakeMigrator(Enumerable.Repeat<Exception?>(new TimeoutException(), 1000).ToArray());
        using var service = Create(migrator, new ListLogger());

        await service.StartAsync(TestContext.Current.CancellationToken);
        await migrator.Retried.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
        await service.StopAsync(TestContext.Current.CancellationToken);

        await service.ExecuteTask!.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.True(service.ExecuteTask.IsCompletedSuccessfully);
    }
}
