using BirraPoint.Api.IntegrationTests.TestHost;
using Npgsql;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

/// <summary>After the host started, the database carries the MassTransit schemas: <c>transport</c> (queues, created by
/// the transport at startup) and <c>messaging</c> (shared inbox and outbox), FR-122. The legacy module outbox and
/// inbox tables are gone (FR-128).</summary>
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

    [Fact]
    public async Task NoModuleSchemaKeepsALegacyOutboxOrInboxTable()
    {
        var connectionString = ConnectionString;

        foreach (var schema in new[] { "organization", "judging", "publication" })
        {
            foreach (var table in new[] { "OutboxMessages", "InboxMessages" })
            {
                Assert.False(await MassTransitDb.TableExistsAsync(connectionString, schema, table), $"{schema}.{table} must be dropped.");
            }
        }
    }
}
