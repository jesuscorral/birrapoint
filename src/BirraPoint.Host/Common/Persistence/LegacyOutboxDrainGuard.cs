using System.Data.Common;
using BirraPoint.Common.Persistence;

namespace BirraPoint.Host.Common.Persistence;

/// <summary>
/// Stops startup, before any context migrates, while a legacy outbox still holds undelivered rows (FR-128). The
/// per-module <c>DropLegacyOutbox</c> migrations each guard only their own schema and commit separately, so an
/// organization drop could land and then be followed by a judging refusal: the previous revision would keep serving
/// but could no longer deliver the judging row (its handler writes the inbox row into the dropped organization
/// table), losing the effect. Checking every legacy outbox at once means nothing migrates unless all are drained.
/// </summary>
internal static class LegacyOutboxDrainGuard
{
    /// <summary>Module schemas that still carry a legacy <c>OutboxMessages</c> table before the drop migrations.</summary>
    public static readonly IReadOnlyList<string> Schemas = [DbSchemas.Organization, DbSchemas.Judging];

    /// <summary>Pure decision: returns the refusal message, or <c>null</c> when every legacy outbox is drained.</summary>
    public static string? Evaluate(IEnumerable<(string Schema, long Undelivered)> undeliveredBySchema)
    {
        ArgumentNullException.ThrowIfNull(undeliveredBySchema);

        var pending = undeliveredBySchema.Where(s => s.Undelivered > 0).ToList();
        if (pending.Count == 0)
        {
            return null;
        }

        var detail = string.Join(", ", pending.Select(s => $"{s.Schema}: {s.Undelivered}"));
        return $"The legacy outbox still holds undelivered (Pending/Delivering) rows [{detail}]; nothing was migrated so no " +
               "pending effect is lost (FR-128). Wait for the previous revision to drain them, then redeploy.";
    }

    /// <summary>Counts the undelivered rows of each legacy outbox that still exists and throws when any remain.</summary>
    public static async Task EnsureDrainedAsync(DbConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var wasOpen = connection.State == System.Data.ConnectionState.Open;
        if (!wasOpen)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            var counts = new List<(string Schema, long Undelivered)>();
            foreach (var schema in Schemas)
            {
                counts.Add((schema, await CountUndeliveredAsync(connection, schema, cancellationToken)));
            }

            var problem = Evaluate(counts);
            if (problem is not null)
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

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
        Justification = "The schema is one of the DbSchemas constants in Schemas, never user input.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "S2077:Formatting SQL queries is security-sensitive",
        Justification = "The schema is one of the DbSchemas constants in Schemas, never user input.")]
    private static async Task<long> CountUndeliveredAsync(DbConnection connection, string schema, CancellationToken cancellationToken)
    {
        await using var exists = connection.CreateCommand();
        exists.CommandText = $"SELECT to_regclass('{schema}.\"OutboxMessages\"') IS NOT NULL";
        if (!(bool)(await exists.ExecuteScalarAsync(cancellationToken))!)
        {
            return 0;
        }

        await using var count = connection.CreateCommand();
        count.CommandText = $"SELECT count(*) FROM {schema}.\"OutboxMessages\" WHERE \"Status\" IN ('Pending', 'Delivering')";
        return (long)(await count.ExecuteScalarAsync(cancellationToken))!;
    }
}
