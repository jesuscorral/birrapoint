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

    /// <summary>Migrations that copy legacy queue data into their own tables and must run before the queue is dropped.</summary>
    private static readonly (string Schema, string MigrationId)[] BackfillMigrations =
    [
        ("organization", "20261219215608_InvitationSendQueuedAt"),
        ("publication", "20261220112439_ResultsPipelineAndDeliveries"),
    ];

    private const string OrganizationHistorySql =
        "SELECT count(*) FROM organization.\"__EFMigrationsHistory\" WHERE \"MigrationId\" = @id";

    private const string PublicationHistorySql =
        "SELECT count(*) FROM publication.\"__EFMigrationsHistory\" WHERE \"MigrationId\" = @id";

    private static async Task<bool> BackfillAppliedAsync(DbConnection connection, string schema, string migrationId, CancellationToken cancellationToken)
    {
        await using var exists = connection.CreateCommand();
        exists.CommandText = "SELECT to_regclass(@table) IS NOT NULL";
        AddParameter(exists, "table", $"{schema}.\"__EFMigrationsHistory\"");
        if (!(bool)(await exists.ExecuteScalarAsync(cancellationToken))!)
        {
            return false;
        }

        await using var applied = connection.CreateCommand();
        if (string.Equals(schema, "organization", StringComparison.Ordinal))
        {
            applied.CommandText = OrganizationHistorySql;
        }
        else if (string.Equals(schema, "publication", StringComparison.Ordinal))
        {
            applied.CommandText = PublicationHistorySql;
        }
        else
        {
            throw new ArgumentOutOfRangeException(nameof(schema), schema, "No history query for this schema.");
        }

        AddParameter(applied, "id", migrationId);
        return (long)(await applied.ExecuteScalarAsync(cancellationToken))! > 0;
    }

    private static void AddParameter(DbCommand command, string name, string value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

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

            var missing = new List<string>();
            foreach (var (schema, migrationId) in BackfillMigrations)
            {
                if (!await BackfillAppliedAsync(connection, schema, migrationId, cancellationToken))
                {
                    missing.Add($"{schema}.{migrationId}");
                }
            }

            if (missing.Count > 0)
            {
                throw new InvalidOperationException(
                    $"The legacy jobs queue (jobs.\"DispatchJobs\") still exists but the backfill migration(s) {string.Join(", ", missing)} " +
                    "have not run, so dropping it would lose dispatch history; nothing was migrated. Deploy the previous release first, then redeploy.");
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
