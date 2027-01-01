using System.Data.Common;

namespace BirraPoint.Host.Common.Persistence;

/// <summary>
/// Stops the start on RabbitMQ, before any context migrates, while the PostgreSQL transport still holds messages for a
/// reaction of this build (FR-398): nothing would read them any more. Messages that wait for their time count too. Error
/// and skipped queues, and queues whose reaction no longer exists, do not: nothing would ever drain them.
/// </summary>
internal static class TransportDrainGuard
{
    /// <summary>Pure decision: returns the refusal message, or <c>null</c> when nothing is waiting.</summary>
    public static string? Evaluate(IReadOnlyCollection<(string Queue, long Waiting)> queues)
    {
        var waiting = queues.Where(q => q.Waiting > 0).OrderBy(q => q.Queue, StringComparer.Ordinal).ToList();
        return waiting.Count == 0
            ? null
            : $"The PostgreSQL transport still holds {waiting.Sum(q => q.Waiting)} messages ({string.Join(", ", waiting.Select(q => $"{q.Queue}: {q.Waiting}"))}); " +
              "on RabbitMQ nothing would handle them, so the application does not start and nothing was migrated (FR-398). " +
              "Set Messaging:Transport:Type back to Postgres, wait until they are handled, and change it again.";
    }

    /// <summary>Counts what waits in <paramref name="consumerQueues"/> and throws when there is anything.</summary>
    public static async Task EnsureDrainedAsync(
        DbConnection connection, IReadOnlyList<string> consumerQueues, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(consumerQueues);

        var wasOpen = connection.State == System.Data.ConnectionState.Open;
        if (!wasOpen)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            if (Evaluate(await CountAsync(connection, consumerQueues, cancellationToken)) is { } problem)
            {
                throw new InvalidOperationException(problem);
            }
        }
        finally
        {
            if (!wasOpen)
            {
                await connection.CloseAsync();
            }
        }
    }

    private static async Task<IReadOnlyCollection<(string Queue, long Waiting)>> CountAsync(
        DbConnection connection, IReadOnlyList<string> consumerQueues, CancellationToken cancellationToken)
    {
        await using var exists = connection.CreateCommand();
        exists.CommandText = "SELECT to_regclass('transport.message_delivery') IS NOT NULL AND to_regclass('transport.queue') IS NOT NULL";
        if (!(bool)(await exists.ExecuteScalarAsync(cancellationToken))!)
        {
            return [];
        }

        await using var count = connection.CreateCommand();
        count.CommandText =
            "SELECT q.name, count(*) FROM transport.message_delivery d JOIN transport.queue q ON q.id = d.queue_id " +
            "WHERE q.type = 1 AND q.name = ANY(@queues) GROUP BY q.name";
        var parameter = count.CreateParameter();
        parameter.ParameterName = "queues";
        parameter.Value = consumerQueues.ToArray();
        count.Parameters.Add(parameter);

        var queues = new List<(string, long)>();
        await using var reader = await count.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            queues.Add((reader.GetString(0), reader.GetInt64(1)));
        }

        return queues;
    }
}
