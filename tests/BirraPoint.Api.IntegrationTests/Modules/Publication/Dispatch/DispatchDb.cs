using System.IO.Compression;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using Npgsql;

namespace BirraPoint.Api.IntegrationTests.Modules.Publication.Dispatch;

internal sealed record PipelineRow(string SheetsStatus, string ArchiveStatus, IReadOnlyList<Guid> PendingRefreshEntryIds);

internal sealed record DeliveryRow(Guid ParticipantId, string Status, int Attempts, string? LastError, DateTimeOffset? SentAt);

internal sealed record StoredFile(DateTimeOffset GeneratedAt, byte[] Bytes);

/// <summary>
/// Raw SQL over the Publication tables of the living data-model (§ResultsPipeline, §ResultEmailDelivery), so the dispatch
/// tests depend on the stored contract and not on the entity types. Schema and table names are fixed constants.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
    Justification = "Test-only helper: SQL text is fixed, values are always parameters.")]
internal static class DispatchDb
{
    public const string GeneratePdfsEntity = "publication.generate-pdfs";
    public const string BundleZipEntity = "publication.bundle-zip";
    public const string SendResultEmailEntity = "publication.send-result-email";
    public const string RefreshResultsEntity = "publication.refresh-results";

    public static async Task<PipelineRow?> PipelineAsync(string connectionString, Guid competitionId)
    {
        await using var connection = await MessagingDb.OpenAsync(connectionString);
        await using var command = new NpgsqlCommand(
            "SELECT \"SheetsStatus\", \"ArchiveStatus\", \"PendingRefreshEntryIds\" FROM publication.\"ResultsPipelines\" WHERE \"CompetitionId\" = @id",
            connection);
        command.Parameters.AddWithValue("id", competitionId);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        if (!await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            return null;
        }

        return new PipelineRow(reader.GetString(0), reader.GetString(1), await reader.GetFieldValueAsync<Guid[]>(2, TestContext.Current.CancellationToken));
    }

    public static async Task<long> PipelineCountAsync(string connectionString, Guid competitionId) =>
        await MessagingDb.CountAsync(
            connectionString, "SELECT count(*) FROM publication.\"ResultsPipelines\" WHERE \"CompetitionId\" = @id", ("id", competitionId));

    public static async Task<IReadOnlyList<DeliveryRow>> DeliveriesAsync(string connectionString, Guid competitionId)
    {
        var rows = new List<DeliveryRow>();
        await using var connection = await MessagingDb.OpenAsync(connectionString);
        await using var command = new NpgsqlCommand(
            "SELECT \"ParticipantId\", \"Status\", \"Attempts\", \"LastError\", \"SentAt\" " +
            "FROM publication.\"ResultEmailDeliveries\" WHERE \"CompetitionId\" = @id ORDER BY \"ParticipantId\"",
            connection);
        command.Parameters.AddWithValue("id", competitionId);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            rows.Add(new DeliveryRow(
                reader.GetGuid(0), reader.GetString(1), reader.GetInt32(2),
                await reader.IsDBNullAsync(3, TestContext.Current.CancellationToken) ? null : reader.GetString(3),
                await reader.IsDBNullAsync(4, TestContext.Current.CancellationToken)
                    ? null : await reader.GetFieldValueAsync<DateTimeOffset>(4, TestContext.Current.CancellationToken)));
        }

        return rows;
    }

    public static async Task<DeliveryRow?> DeliveryAsync(string connectionString, Guid competitionId, Guid participantId) =>
        (await DeliveriesAsync(connectionString, competitionId)).FirstOrDefault(d => d.ParticipantId == participantId);

    public static Task<long> SheetCountAsync(string connectionString, Guid competitionId) =>
        MessagingDb.CountAsync(
            connectionString,
            "SELECT count(*) FROM publication.\"GeneratedScoreSheets\" s " +
            "JOIN organization.\"BeerEntries\" e ON e.\"Id\" = s.\"BeerEntryId\" WHERE e.\"CompetitionId\" = @id",
            ("id", competitionId));

    public static async Task<StoredFile?> SheetAsync(string connectionString, Guid entryId) =>
        await ReadFileAsync(
            connectionString, "SELECT \"GeneratedAt\", \"PdfBytes\" FROM publication.\"GeneratedScoreSheets\" WHERE \"BeerEntryId\" = @id", entryId);

    public static async Task<StoredFile?> ArchiveAsync(string connectionString, Guid competitionId) =>
        await ReadFileAsync(
            connectionString, "SELECT \"GeneratedAt\", \"ZipBytes\" FROM publication.\"ResultsArchives\" WHERE \"CompetitionId\" = @id", competitionId);

    public static async Task SeedPipelineAsync(
        string connectionString, Guid competitionId, string sheetsStatus, string archiveStatus, params Guid[] pendingRefreshEntryIds) =>
        await MessagingDb.ExecuteAsync(
            connectionString,
            "INSERT INTO publication.\"ResultsPipelines\" (\"CompetitionId\", \"SheetsStatus\", \"ArchiveStatus\", \"PendingRefreshEntryIds\", \"CreatedAt\", \"UpdatedAt\") " +
            "VALUES (@id, @sheets, @archive, @pending, now(), now())",
            ("id", competitionId), ("sheets", sheetsStatus), ("archive", archiveStatus), ("pending", pendingRefreshEntryIds));

    /// <summary>A stored score sheet as an earlier run of the sheets step left it, so a test can start from a chain stopped after that
    /// step without racing the consumers.</summary>
    public static async Task SeedSheetAsync(string connectionString, Guid beerEntryId, byte[] pdfBytes) =>
        await MessagingDb.ExecuteAsync(
            connectionString,
            "INSERT INTO publication.\"GeneratedScoreSheets\" (\"Id\", \"BeerEntryId\", \"PdfBytes\", \"GeneratedAt\", \"CreatedAt\", \"UpdatedAt\") " +
            "VALUES (@id, @entry, @bytes, now() - interval '1 hour', now() - interval '1 hour', now() - interval '1 hour')",
            ("id", Guid.NewGuid()), ("entry", beerEntryId), ("bytes", pdfBytes));

    /// <summary>A stored results ZIP as an earlier run (or a previous application version) left it.</summary>
    public static async Task SeedArchiveAsync(string connectionString, Guid competitionId, byte[] zipBytes) =>
        await MessagingDb.ExecuteAsync(
            connectionString,
            "INSERT INTO publication.\"ResultsArchives\" (\"Id\", \"CompetitionId\", \"ZipBytes\", \"GeneratedAt\", \"CreatedAt\", \"UpdatedAt\") " +
            "VALUES (@id, @competition, @bytes, now() - interval '1 hour', now() - interval '1 hour', now() - interval '1 hour')",
            ("id", Guid.NewGuid()), ("competition", competitionId), ("bytes", zipBytes));

    /// <summary>A delivery row as the archive step leaves it, without the message that would normally accompany it.</summary>
    public static async Task SeedDeliveryAsync(
        string connectionString, Guid competitionId, Guid participantId, string status, int attempts = 0, string? lastError = null) =>
        await MessagingDb.ExecuteAsync(
            connectionString,
            "INSERT INTO publication.\"ResultEmailDeliveries\" (\"Id\", \"CompetitionId\", \"ParticipantId\", \"Status\", \"Attempts\", \"LastError\", \"CreatedAt\", \"UpdatedAt\") " +
            "VALUES (@row, @competition, @participant, @status, @attempts, @error, now(), now())",
            ("row", Guid.NewGuid()), ("competition", competitionId), ("participant", participantId),
            ("status", status), ("attempts", attempts), ("error", (object?)lastError ?? DBNull.Value));

    /// <summary>The PDFs inside a results ZIP, by entry path.</summary>
    public static async Task<IReadOnlyDictionary<string, byte[]>> ZipEntriesAsync(byte[] zipBytes)
    {
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            await using var stream = await entry.OpenAsync(TestContext.Current.CancellationToken);
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy, TestContext.Current.CancellationToken);
            entries[entry.FullName] = copy.ToArray();
        }

        return entries;
    }

    private static async Task<StoredFile?> ReadFileAsync(string connectionString, string sql, Guid id)
    {
        await using var connection = await MessagingDb.OpenAsync(connectionString);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        if (!await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            return null;
        }

        return new StoredFile(
            await reader.GetFieldValueAsync<DateTimeOffset>(0, TestContext.Current.CancellationToken), (byte[])reader.GetValue(1));
    }
}

/// <summary>Non-null assertion that returns the value, for tests that go on to read it.</summary>
internal static class Expect
{
    public static T NotNull<T>(T? value)
        where T : class
    {
        Assert.NotNull(value);
        return value;
    }
}
