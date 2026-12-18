using Npgsql;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

/// <summary>
/// Raw SQL helpers, so the tests depend on the stored contract (table and column names of the living data-model). Schemas and table names are fixed constants, never input.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
    Justification = "Test-only helper: SQL text is built from fixed schema constants, values are always parameters.")]
internal static class MessagingDb
{
    public const string Organization = "organization";
    public const string Judging = "judging";
    public const string Publication = "publication";

    public const string CompetitionFinalized = "organization.competition-finalized";
    public const string JudgeEmailChanged = "organization.judge-email-changed";
    public const string TableJudgesChanged = "judging.table-judges-changed";
    public const string EvaluationCorrected = "judging.evaluation-corrected";

    public static async Task<NpgsqlConnection> OpenAsync(string connectionString)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        return connection;
    }

    public static async Task<object?> ScalarAsync(string connectionString, string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = await OpenAsync(connectionString);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
    }

    public static async Task<long> CountAsync(string connectionString, string sql, params (string Name, object Value)[] parameters) =>
        (long)(await ScalarAsync(connectionString, sql, parameters))!;

    public static async Task ExecuteAsync(string connectionString, string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = await OpenAsync(connectionString);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    public static Task<long> JobCountAsync(string connectionString, Guid competitionId, string type) =>
        CountAsync(
            connectionString,
            "SELECT count(*) FROM jobs.\"DispatchJobs\" WHERE \"CompetitionId\" = @group AND \"Type\" = @type",
            ("group", competitionId), ("type", type));
}
