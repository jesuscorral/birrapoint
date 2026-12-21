using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

/// <summary>Makes the next save of a module context fail while armed, to prove that a unit of work that does not
/// commit leaves no message behind (FR-096, FR-124).</summary>
internal sealed class ArmedSaveFailure : SaveChangesInterceptor
{
    private volatile bool _armed;

    public void Arm() => _armed = true;

    public void Disarm() => _armed = false;

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ThrowWhenArmed();
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        ThrowWhenArmed();
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void ThrowWhenArmed()
    {
        if (_armed)
        {
            throw new InvalidOperationException("Injected failure before the unit of work commits.");
        }
    }
}

/// <summary>A test host and the probe wired into it.</summary>
internal sealed class MessagingHost(WebApplicationFactory<Program> factory, ArmedSaveFailure failure) : IAsyncDisposable
{
    public WebApplicationFactory<Program> Factory { get; } = factory;

    public ArmedSaveFailure Failure { get; } = failure;

    public IServiceProvider Services => Factory.Services;

    public ValueTask DisposeAsync() => Factory.DisposeAsync();
}

/// <summary>Raw SQL over the <c>messaging</c> (outbox/inbox) and <c>transport</c> (queues) schemas, so the tests depend
/// on the stored contract and not on library types. Only fixed SQL; values are always parameters.</summary>
internal static class MassTransitDb
{
    /// <summary>Outbox rows still waiting for delivery whose message type matches <paramref name="entityName"/>
    /// (for example <c>organization.competition-finalized</c>) and, optionally, whose body names the competition.</summary>
    public static async Task<long> OutboxRowCountAsync(string connectionString, string entityName, Guid? competitionId = null)
    {
        await using var connection = await MessagingDb.OpenAsync(connectionString);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM messaging.\"OutboxMessage\" WHERE \"MessageType\" ILIKE @type AND (@competition::text IS NULL OR \"Body\" ILIKE @body)",
            connection);
        command.Parameters.AddWithValue("type", $"%{entityName}%");
        command.Parameters.AddWithValue("competition", competitionId?.ToString() ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("body", $"%{competitionId}%");
        return (long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    /// <summary>Stored bodies (envelopes) of the outbox rows of one message type, as JSON.</summary>
    public static async Task<IReadOnlyList<JsonDocument>> OutboxBodiesAsync(string connectionString, string entityName)
    {
        var bodies = new List<JsonDocument>();
        await using var connection = await MessagingDb.OpenAsync(connectionString);
        await using var command = new NpgsqlCommand(
            "SELECT \"Body\" FROM messaging.\"OutboxMessage\" WHERE \"MessageType\" ILIKE @type ORDER BY \"SequenceNumber\"", connection);
        command.Parameters.AddWithValue("type", $"%{entityName}%");
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            bodies.Add(JsonDocument.Parse(reader.GetString(0)));
        }

        return bodies;
    }

    /// <summary>Deliveries sitting in a transport queue (ready, locked or scheduled), optionally for one message id. The
    /// transport keeps <c>&lt;queue&gt;_error</c> and <c>&lt;queue&gt;_skipped</c> as same-named rows of <c>transport.queue</c> with
    /// <c>type</c> 2 and 3; the live queue is type 1.</summary>
    public static async Task<long> QueueDeliveriesAsync(string connectionString, string queueName, Guid? messageId = null)
    {
        await using var connection = await MessagingDb.OpenAsync(connectionString);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM transport.message_delivery d " +
            "JOIN transport.queue q ON q.id = d.queue_id " +
            "JOIN transport.message m ON m.transport_message_id = d.transport_message_id " +
            "WHERE q.name = @queue AND q.type = 1 AND (@id::uuid IS NULL OR m.message_id = @id)", connection);
        command.Parameters.AddWithValue("queue", queueName);
        command.Parameters.AddWithValue("id", messageId is { } id ? id : (object)DBNull.Value);
        return (long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    /// <summary>Outbox rows plus consumer-queue deliveries (error and skipped queues excluded) whose body names the
    /// competition: the reactions still in flight for that competition only, whatever other tests left on the server.</summary>
    public static async Task<long> InFlightForCompetitionAsync(string connectionString, Guid competitionId)
    {
        await using var connection = await MessagingDb.OpenAsync(connectionString);
        await using var command = new NpgsqlCommand(
            "SELECT (SELECT count(*) FROM messaging.\"OutboxMessage\" WHERE \"Body\" ILIKE @body) + " +
            "(SELECT count(*) FROM transport.message_delivery d " +
            "JOIN transport.queue q ON q.id = d.queue_id " +
            "JOIN transport.message m ON m.transport_message_id = d.transport_message_id " +
            "WHERE q.type = 1 AND m.body::text ILIKE @body)",
            connection);
        command.Parameters.AddWithValue("body", $"%{competitionId}%");
        return (long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    /// <summary>Deliveries of the message still waiting in a consumer queue: error and skipped queues are not counted.</summary>
    public static async Task<long> PendingDeliveriesAsync(string connectionString, Guid messageId)
    {
        await using var connection = await MessagingDb.OpenAsync(connectionString);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM transport.message_delivery d " +
            "JOIN transport.queue q ON q.id = d.queue_id " +
            "JOIN transport.message m ON m.transport_message_id = d.transport_message_id " +
            "WHERE m.message_id = @id AND q.type = 1",
            connection);
        command.Parameters.AddWithValue("id", messageId);
        return (long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    /// <summary>Message ids a consumer finished handling (the consumer inbox keeps one row per message and consumer, so
    /// this survives the delivery of the outbox row and a restart).</summary>
    public static async Task<long> ConsumedCountAsync(string connectionString, Guid messageId) =>
        await MessagingDb.CountAsync(
            connectionString,
            "SELECT count(*) FROM messaging.\"InboxState\" WHERE \"MessageId\" = @id AND \"Consumed\" IS NOT NULL", ("id", messageId));

    /// <summary>Message id of the single outbox row of a type and competition still waiting for delivery.</summary>
    public static async Task<Guid> OutboxMessageIdAsync(string connectionString, string entityName, Guid competitionId)
    {
        await using var connection = await MessagingDb.OpenAsync(connectionString);
        await using var command = new NpgsqlCommand(
            "SELECT \"MessageId\" FROM messaging.\"OutboxMessage\" WHERE \"MessageType\" ILIKE @type AND \"Body\" ILIKE @body", connection);
        command.Parameters.AddWithValue("type", $"%{entityName}%");
        command.Parameters.AddWithValue("body", $"%{competitionId}%");
        return (Guid)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    /// <summary>Queues of a given kind (<c>_error</c> or <c>_skipped</c>) holding the message, named with that suffix.</summary>
    public static async Task<IReadOnlyList<string>> QueuesHoldingAsync(string connectionString, Guid messageId, string suffix)
    {
        var queues = new List<string>();
        await using var connection = await MessagingDb.OpenAsync(connectionString);
        await using var command = new NpgsqlCommand(
            "SELECT q.name FROM transport.message_delivery d " +
            "JOIN transport.queue q ON q.id = d.queue_id " +
            "JOIN transport.message m ON m.transport_message_id = d.transport_message_id " +
            "WHERE m.message_id = @id AND q.type = @type ORDER BY q.name", connection);
        command.Parameters.AddWithValue("id", messageId);
        command.Parameters.AddWithValue("type", suffix switch
        {
            "_error" => 2,
            "_skipped" => 3,
            _ => throw new ArgumentOutOfRangeException(nameof(suffix), suffix, "Use _error or _skipped."),
        });
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            queues.Add(reader.GetString(0) + suffix);
        }

        return queues;
    }

    /// <summary>Name of the queue a module consumer reads the given message type from.</summary>
    public static async Task<string> ConsumerQueueOfAsync(string connectionString, string entityName)
    {
        var name = await MessagingDb.ScalarAsync(
            connectionString,
            "SELECT q.name FROM transport.topic t " +
            "JOIN transport.queue_subscription s ON s.source_id = t.id " +
            "JOIN transport.queue q ON q.id = s.destination_id " +
            "WHERE t.name ILIKE @topic AND q.type = 1 ORDER BY q.name LIMIT 1",
            ("topic", $"%{entityName}%"));
        return (string?)name ?? throw new InvalidOperationException($"No queue is bound to {entityName}.");
    }

    public static async Task<bool> SchemaExistsAsync(string connectionString, string schema) =>
        (bool)(await MessagingDb.ScalarAsync(
            connectionString, "SELECT EXISTS (SELECT 1 FROM information_schema.schemata WHERE schema_name = @schema)", ("schema", schema)))!;

    public static async Task<bool> TableExistsAsync(string connectionString, string schema, string table) =>
        (bool)(await MessagingDb.ScalarAsync(
            connectionString,
            "SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = @schema AND table_name = @table)",
            ("schema", schema), ("table", table)))!;
}
