using System.Data.Common;

namespace BirraPoint.Host.Common.Persistence;

/// <summary>
/// Stops startup, before any context migrates, while the legacy <c>jobs."DispatchJobs"</c> queue still holds
/// undelivered rows (FR-142). The <c>DropLegacyJobs</c> migration refuses the same condition, but it runs after the
/// building-block contexts; checking first means nothing migrates unless the queue is drained, so the previous revision
/// keeps working and no pending dispatch is lost.
/// </summary>
internal static class LegacyJobsDrainGuard
{
    /// <summary>Pure decision: returns the refusal message, or <c>null</c> when nothing is left to run.</summary>
    public static string? Evaluate(long undelivered) =>
        undelivered > 0
            ? $"The legacy jobs queue (jobs.\"DispatchJobs\") still holds {undelivered} undelivered (Pending/Running) rows; nothing was " +
              "migrated so no pending dispatch is lost (FR-142). Wait for the previous revision to drain them, then redeploy."
            : null;

    /// <summary>Counts the undelivered rows of the legacy queue when it exists and throws when any remain.</summary>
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
            await using var exists = connection.CreateCommand();
            exists.CommandText = "SELECT to_regclass('jobs.\"DispatchJobs\"') IS NOT NULL";
            if (!(bool)(await exists.ExecuteScalarAsync(cancellationToken))!)
            {
                return;
            }

            await using var count = connection.CreateCommand();
            count.CommandText = "SELECT count(*) FROM jobs.\"DispatchJobs\" WHERE \"Status\" IN ('Pending', 'Running')";
            var problem = Evaluate((long)(await count.ExecuteScalarAsync(cancellationToken))!);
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
}
