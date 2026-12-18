using MassTransit;
using MassTransit.SqlTransport;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BirraPoint.Common.Messaging;

/// <summary>Creates the SQL transport schema and objects at startup (R-108-3). Unlike the library's own migration service
/// it does not stop the host when the database is unreachable: the liveness probe has to stay up while the readiness
/// probe reports the outage, as for every other database dependency.</summary>
internal sealed partial class TransportInfrastructureHostedService(
    ISqlTransportDatabaseMigrator migrator, IOptions<SqlTransportOptions> options, ILogger<TransportInfrastructureHostedService> logger)
    : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await migrator.CreateSchemaIfNotExist(options.Value, cancellationToken).ConfigureAwait(false);
            await migrator.CreateInfrastructure(options.Value, cancellationToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Any failure to reach the database is an outage to report, not a reason to refuse to start.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            InfrastructureUnavailable(logger, ex.GetType().Name);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Warning, Message = "The messaging transport schema could not be created ({ExceptionType}); messaging stays down until the database is reachable.")]
    private static partial void InfrastructureUnavailable(ILogger logger, string exceptionType);
}
