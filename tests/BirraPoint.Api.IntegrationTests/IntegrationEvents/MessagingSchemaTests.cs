using BirraPoint.Api.IntegrationTests.TestHost;
using Npgsql;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

/// <summary>After the host started, the database carries the MassTransit schemas: <c>transport</c> (queues, created by
/// the transport at startup) and <c>messaging</c> (shared inbox and outbox), FR-122. The legacy module outbox and
/// inbox tables keep their documented shape until they are dropped (FR-128).</summary>
public sealed class MessagingSchemaTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private string ConnectionString
    {
        get
        {
            _ = factory.Services; // starts the host: the transport creates its schema while starting
            return factory.ConnectionString;
        }
    }

    [Fact]
    public async Task TheTransportSchemaExistsAfterStartupWithItsQueueTables()
    {
        var connectionString = ConnectionString;

        Assert.True(await MassTransitDb.SchemaExistsAsync(connectionString, "transport"));
        foreach (var table in new[] { "queue", "topic", "message", "message_delivery", "queue_subscription", "topic_subscription" })
        {
            Assert.True(await MassTransitDb.TableExistsAsync(connectionString, "transport", table), $"transport.{table} is missing.");
        }
    }

    [Theory]
    [InlineData("InboxState", "MessageId", "ConsumerId", "Delivered")]
    [InlineData("OutboxState", "OutboxId", "Created", "Delivered")]
    [InlineData("OutboxMessage", "SequenceNumber", "MessageId", "Body")]
    public async Task TheSharedMessagingSchemaHasTheInboxAndOutboxTables(string table, string first, string second, string third)
    {
        var connectionString = ConnectionString;

        Assert.True(await MassTransitDb.TableExistsAsync(connectionString, "messaging", table), $"messaging.{table} is missing.");
        var columns = await ColumnsAsync("messaging", table);
        foreach (var column in new[] { first, second, third })
        {
            Assert.Contains(columns, c => c.StartsWith($"{column}:", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task NoModuleSchemaOwnsAMassTransitTable()
    {
        var connectionString = ConnectionString;

        foreach (var schema in new[] { "organization", "judging", "publication" })
        {
            foreach (var table in new[] { "InboxState", "OutboxState", "OutboxMessage" })
            {
                Assert.False(await MassTransitDb.TableExistsAsync(connectionString, schema, table), $"{schema}.{table} must not exist.");
            }
        }
    }

    private static readonly string[] OutboxColumns =
    [
        "Attempts:integer", "Id:uuid", "LastError:character varying", "LeaseExpiresAt:timestamp with time zone",
        "LeaseOwner:character varying", "NextAttemptAt:timestamp with time zone", "OccurredAt:timestamp with time zone",
        "PayloadJson:jsonb", "Status:character varying", "Type:character varying", "Version:integer",
    ];

    private static readonly string[] InboxColumns =
    [
        "EventId:uuid", "Handler:character varying", "ProcessedAt:timestamp with time zone",
    ];

    private async Task<string[]> ColumnsAsync(string schema, string table)
    {
        await using var connection = await MessagingDb.OpenAsync(ConnectionString);
        await using var command = new NpgsqlCommand(
            "SELECT column_name || ':' || data_type FROM information_schema.columns " +
            "WHERE table_schema = @schema AND table_name = @table ORDER BY column_name", connection);
        command.Parameters.AddWithValue("schema", schema);
        command.Parameters.AddWithValue("table", table);
        var columns = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            columns.Add(reader.GetString(0));
        }

        return [.. columns.Order(StringComparer.Ordinal)];
    }

    private async Task<string[]> IndexesAsync(string schema, string table)
    {
        await using var connection = await MessagingDb.OpenAsync(ConnectionString);
        await using var command = new NpgsqlCommand(
            "SELECT indexname FROM pg_indexes WHERE schemaname = @schema AND tablename = @table ORDER BY indexname", connection);
        command.Parameters.AddWithValue("schema", schema);
        command.Parameters.AddWithValue("table", table);
        var indexes = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            indexes.Add(reader.GetString(0));
        }

        return [.. indexes.Order(StringComparer.Ordinal)];
    }

    [Theory]
    [InlineData("organization")]
    [InlineData("judging")]
    public async Task PublishingModulesOwnAnOutboxWithTheDocumentedColumnsAndIndexes(string schema)
    {
        Assert.Equal(OutboxColumns, await ColumnsAsync(schema, "OutboxMessages"));
        Assert.Equal(
            [
                $"IX_{schema}_OutboxMessages_Status_LeaseExpiresAt",
                $"IX_{schema}_OutboxMessages_Status_NextAttemptAt",
                $"PK_{schema}_OutboxMessages",
            ],
            await IndexesAsync(schema, "OutboxMessages"));
    }

    [Theory]
    [InlineData("organization")]
    [InlineData("judging")]
    [InlineData("publication")]
    public async Task SubscribingModulesOwnAnInboxKeyedByEventAndHandler(string schema)
    {
        Assert.Equal(InboxColumns, await ColumnsAsync(schema, "InboxMessages"));
        Assert.Equal(
            [$"IX_{schema}_InboxMessages_ProcessedAt", $"PK_{schema}_InboxMessages"],
            await IndexesAsync(schema, "InboxMessages"));
    }

    [Fact]
    public async Task PublicationHasNoOutbox() =>
        Assert.Empty(await ColumnsAsync("publication", "OutboxMessages"));
}
