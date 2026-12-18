using MassTransit;
using MassTransit.SqlTransport;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace BirraPoint.Common.Messaging;

/// <summary>Creates the SQL transport schema and objects in the background (R-108-3). Unlike the library's own migration
/// service it never stops the host: while the database is unreachable the liveness probe stays up and the readiness probe
/// reports the outage, as for every other database dependency, and creation is retried with capped exponential backoff
/// until it succeeds. A failure the database will not cure by waiting (a permission or syntax error) is logged once and
/// ends the attempts.</summary>
internal sealed partial class TransportInfrastructureHostedService(
    ISqlTransportDatabaseMigrator migrator, IOptions<SqlTransportOptions> options, ILogger<TransportInfrastructureHostedService> logger)
    : BackgroundService
{
    internal TimeSpan InitialDelay { get; init; } = TimeSpan.FromSeconds(1);

    internal TimeSpan MaxDelay { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>The first attempt is awaited here: the host starts the bus after this service, so with the database up
    /// the schema exists before the receive endpoints start. Only a transient failure hands over to the background loop.</summary>
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        if (await TryCreateAsync(InitialDelay, cancellationToken).ConfigureAwait(false) == Outcome.Retry)
        {
            await base.StartAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = InitialDelay;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(delay, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaxDelay.Ticks));
            if (await TryCreateAsync(delay, stoppingToken).ConfigureAwait(false) != Outcome.Retry)
            {
                return;
            }
        }
    }

    private enum Outcome
    {
        Done,
        Retry,
        Stop,
    }

    private async Task<Outcome> TryCreateAsync(TimeSpan nextDelay, CancellationToken cancellationToken)
    {
        try
        {
            await migrator.CreateSchemaIfNotExist(options.Value, cancellationToken).ConfigureAwait(false);
            await migrator.CreateInfrastructure(options.Value, cancellationToken).ConfigureAwait(false);
            InfrastructureCreated(logger);
            return Outcome.Done;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Outcome.Stop;
        }
        catch (PostgresException ex) when (!ex.IsTransient)
        {
            InfrastructureRejected(logger, ex.SqlState, ex.MessageText);
            return Outcome.Stop;
        }
#pragma warning disable CA1031 // Any other failure is treated as an outage and retried, never as a reason to stop the host.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            InfrastructureUnavailable(logger, ex.GetType().Name, (ex as PostgresException)?.SqlState, nextDelay);
            return Outcome.Retry;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The messaging transport schema is in place.")]
    private static partial void InfrastructureCreated(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The messaging transport schema could not be created ({ExceptionType}, SqlState {SqlState}); retrying in {Delay}.")]
    private static partial void InfrastructureUnavailable(ILogger logger, string exceptionType, string? sqlState, TimeSpan delay);

    [LoggerMessage(Level = LogLevel.Error, Message = "The messaging transport schema was rejected by the database (SqlState {SqlState}: {MessageText}); messaging stays down until this is fixed and the host restarted.")]
    private static partial void InfrastructureRejected(ILogger logger, string? sqlState, string? messageText);
}
