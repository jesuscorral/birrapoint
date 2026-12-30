using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using Npgsql;

namespace BirraPoint.Api.IntegrationTests.TestHost;

/// <summary>Reads every table that exists, so a table added later is covered without anyone remembering it.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
    Justification = "Test-only helper: the names come from the catalog of the test database, values are always parameters.")]
internal static class WholeDatabase
{
    /// <summary>The tables with a row that contains <paramref name="value"/> in any column, whatever its case.</summary>
    public static async Task<IReadOnlyList<string>> TablesWithAsync(string connectionString, string value)
    {
        var found = new List<string>();
        await using var connection = await MessagingDb.OpenAsync(connectionString);
        foreach (var table in await TablesAsync(connection))
        {
            await using var command = new NpgsqlCommand(
                $"SELECT EXISTS (SELECT 1 FROM {table} t WHERE position(lower(@value) IN lower(t::text)) > 0)", connection);
            command.Parameters.AddWithValue("value", value);
            if ((bool)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!)
            {
                found.Add(table);
            }
        }

        return found;
    }

    /// <summary>A digest of every row of the application's own tables, to prove that nothing changed.</summary>
    public static async Task<IReadOnlyDictionary<string, string>> SnapshotAsync(string connectionString)
    {
        var digests = new Dictionary<string, string>(StringComparer.Ordinal);
        await using var connection = await MessagingDb.OpenAsync(connectionString);
        foreach (var table in (await TablesAsync(connection)).Where(t => !t.StartsWith("transport.", StringComparison.Ordinal)
            && !t.StartsWith("messaging.", StringComparison.Ordinal)))
        {
            await using var command = new NpgsqlCommand(
                $"SELECT coalesce(md5(string_agg(t::text, '|' ORDER BY t::text)), '') FROM {table} t", connection);
            digests[table] = (string)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        }

        return digests;
    }

    private static async Task<List<string>> TablesAsync(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand(
            "SELECT format('%I.%I', table_schema, table_name) FROM information_schema.tables " +
            "WHERE table_type = 'BASE TABLE' AND table_schema NOT IN ('pg_catalog', 'information_schema') ORDER BY 1", connection);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        var tables = new List<string>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            tables.Add(reader.GetString(0));
        }

        return tables;
    }
}
