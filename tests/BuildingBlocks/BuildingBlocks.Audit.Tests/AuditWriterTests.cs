using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace BuildingBlocks.Audit.Tests;

/// <summary>AuditWriter stages an AuditLog row on the host's DbContext without calling SaveChanges, so the
/// audit entry commits atomically with whatever business change the caller persists.</summary>
public sealed class AuditWriterTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 11, 4, 18, 30, 0, TimeSpan.Zero);

    private TestDbContext NewContext() => new(fixture.Options);

    private static AuditWriter<TestDbContext> Writer(TestDbContext db, string actor = "actor-42") =>
        new(db, new FixedActor(actor), new FixedTimeProvider(Now));

    [Fact]
    public async Task RecordStagesARowThatPersistsOnTheCallersSaveChanges()
    {
        await using var db = NewContext();
        var entityId = Guid.NewGuid().ToString();

        Writer(db).Record("OrderCorrected", "Order", entityId,
            before: new Dictionary<string, object?>(StringComparer.Ordinal) { ["Total"] = 30 },
            after: new Dictionary<string, object?>(StringComparer.Ordinal) { ["Total"] = 35 });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await using var verify = NewContext();
        var stored = await verify.AuditLogs.AsNoTracking()
            .SingleAsync(a => a.EntityId == entityId, TestContext.Current.CancellationToken);

        Assert.NotEqual(Guid.Empty, stored.Id);
        Assert.Equal("actor-42", stored.ActorUserId);
        Assert.Equal("OrderCorrected", stored.Action);
        Assert.Equal("Order", stored.EntityType);
        Assert.Equal(Now, stored.OccurredAt);

        using var data = JsonDocument.Parse(stored.DataJson);
        Assert.Equal(30, data.RootElement.GetProperty("before").GetProperty("Total").GetInt32());
        Assert.Equal(35, data.RootElement.GetProperty("after").GetProperty("Total").GetInt32());
    }

    [Fact]
    public async Task RecordAsStoresTheGivenActorWithoutAskingForTheCaller()
    {
        await using var db = NewContext();
        var entityId = Guid.NewGuid().ToString();
        var writer = new AuditWriter<TestDbContext>(db, new NoActor(), new FixedTimeProvider(Now));

        writer.RecordAs("provider-webhook", "AccountChanged", "Account", entityId, after: new { Enabled = true });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await using var verify = NewContext();
        var stored = await verify.AuditLogs.AsNoTracking()
            .SingleAsync(a => a.EntityId == entityId, TestContext.Current.CancellationToken);
        Assert.Equal("provider-webhook", stored.ActorUserId);
    }

    /// <summary>What a request without a session does.</summary>
    private sealed class NoActor : IAuditActorAccessor
    {
        public string ActorUserId => throw new InvalidOperationException("No caller.");
    }

    [Fact]
    public async Task RecordAcceptsANullBeforeForCreationStyleActions()
    {
        await using var db = NewContext();
        var entityId = Guid.NewGuid().ToString();

        Writer(db).Record("UserInvited", "User", entityId, before: null, after: new { Email = "user@example.test" });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await using var verify = NewContext();
        var stored = await verify.AuditLogs.AsNoTracking()
            .SingleAsync(a => a.EntityId == entityId, TestContext.Current.CancellationToken);

        using var data = JsonDocument.Parse(stored.DataJson);
        Assert.Equal(JsonValueKind.Null, data.RootElement.GetProperty("before").ValueKind);
        Assert.Equal("user@example.test", data.RootElement.GetProperty("after").GetProperty("Email").GetString());
    }

    [Fact]
    public async Task ReplacingAnActorChangesOnlyTheirNameInTheirEntries()
    {
        var actor = $"person-{Guid.NewGuid():N}";
        var replacement = $"erased-{Guid.NewGuid():N}";
        var entityId = Guid.NewGuid().ToString();
        await using var db = NewContext();
        Writer(db, actor).Record("First", "Order", entityId, after: new { Total = 1 });
        Writer(db, "someone-else").Record("Second", "Order", entityId);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await Writer(db).ReplaceActorAsync(actor, replacement, TestContext.Current.CancellationToken);

        await using var verify = NewContext();
        var stored = await verify.AuditLogs.AsNoTracking()
            .Where(a => a.EntityId == entityId)
            .ToDictionaryAsync(a => a.Action, TestContext.Current.CancellationToken);
        Assert.Equal(replacement, stored["First"].ActorUserId);
        Assert.Contains("1", stored["First"].DataJson, StringComparison.Ordinal);
        Assert.Equal(Now, stored["First"].OccurredAt);
        Assert.Equal("someone-else", stored["Second"].ActorUserId);
    }

    [Fact]
    public async Task NothingPersistsWhenTheCallerNeverCallsSaveChanges()
    {
        var entityId = Guid.NewGuid().ToString();
        await using (var db = NewContext())
        {
            Writer(db).Record("Closed", "Table", entityId);
            Assert.True(db.ChangeTracker.HasChanges());
        }

        await using var verify = NewContext();
        Assert.False(await verify.AuditLogs.AsNoTracking()
            .AnyAsync(a => a.EntityId == entityId, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("", "Entity", "1")]
    [InlineData("Action", " ", "1")]
    [InlineData("Action", "Entity", "")]
    public async Task RecordRejectsBlankIdentifiers(string action, string entityType, string entityId)
    {
        await using var db = NewContext();

        Assert.ThrowsAny<ArgumentException>(() => Writer(db).Record(action, entityType, entityId));
    }
}
