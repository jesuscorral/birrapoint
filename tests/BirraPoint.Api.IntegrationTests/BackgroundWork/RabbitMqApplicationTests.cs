using System.Net;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.Modules.Publication.Dispatch;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Common.Messaging;
using BirraPoint.Host.Common.Persistence;
using BuildingBlocks.EmailSender;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.BackgroundWork;

/// <summary>The whole application on RabbitMQ (SC-139, FR-397, FR-398).</summary>
public sealed class RabbitMqApplicationTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private const int Brewers = 6;

    private static FakeEmailSender EmailOf(MessagingHost host) => (FakeEmailSender)host.Services.GetRequiredService<IEmailSender>();

    private static async Task<string> NewVirtualHostAsync() => await (await RabbitMqServer.SharedAsync()).NewVirtualHostAsync();

    [Fact]
    public async Task AFinalizedCompetitionGetsItsPdfsArchiveAndEmailsOnceWithARestartHalfWay()
    {
        var address = await NewVirtualHostAsync();
        ClosedCompetition closed;
        Dictionary<string, int> sentBefore;
        await using (var first = NewMessagingHost(rabbitMq: address))
        {
            using var organizer = OrganizerClient(first.Factory, NewOrganizerSub());
            closed = await SeedClosedCompetitionAsync(first.Factory, organizer, "BrokerFlow", entryCount: Brewers);
            Assert.Equal(HttpStatusCode.OK, (await TransitionAsync(organizer, closed.CompetitionId, "Finalized")).StatusCode);
            await EventualAssert.TrueAsync(
                async () => await DispatchDb.PipelineAsync(ConnectionString, closed.CompetitionId) is { SheetsStatus: "Completed" },
                "the sheets are ready", EventualAssert.PipelineTimeout);
            var emails = EmailOf(first);
            await first.DisposeAsync();
            sentBefore = closed.Entries.ToDictionary(e => e.ParticipantEmail, e => emails.SentCount(e.ParticipantEmail), StringComparer.Ordinal);
        }

        await using var second = NewMessagingHost(rabbitMq: address);
        _ = second.Services;
        await EventualAssert.TrueAsync(
            async () =>
            {
                var deliveries = await DispatchDb.DeliveriesAsync(ConnectionString, closed.CompetitionId);
                return deliveries.Count == Brewers && deliveries.All(d => d.Status == "Completed");
            },
            "every email sent", EventualAssert.PipelineTimeout);

        Assert.Equal(Brewers, await DispatchDb.SheetCountAsync(ConnectionString, closed.CompetitionId));
        var archive = Expect.NotNull(await DispatchDb.ArchiveAsync(ConnectionString, closed.CompetitionId));
        Assert.Equal(Brewers, (await DispatchDb.ZipEntriesAsync(archive.Bytes)).Count);
        Assert.All(closed.Entries, e => Assert.Equal(1, sentBefore[e.ParticipantEmail] + EmailOf(second).SentCount(e.ParticipantEmail)));
    }

    [Fact]
    public async Task WithoutTheBrokerTheApplicationStartsSavesAndStaysReady()
    {
        await using var host = NewMessagingHost(
            rabbitMq: "amqp://localhost:1", settings: new Dictionary<string, string?> { ["Messaging:WaitUntilStarted"] = "false" });
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());

        await CreateCompetitionAsync(organizer);
        var health = await organizer.GetAsync(Urls.Rel("/health"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("Degraded", await health.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    // FR-398: with the queue names of the real consumers, and before anything migrates.
    [Fact]
    public async Task TheStartIsRefusedWhileTheDatabaseTransportHoldsWork()
    {
        await using (var onPostgres = NewMessagingHost())
        {
            var queues = onPostgres.Services.GetRequiredService<MessagingTopology>().ConsumerQueues;
            Assert.Equal(12, queues.Count);
            Assert.Equal(
                queues.Count, await MessagingDb.CountAsync(ConnectionString, "SELECT count(*) FROM transport.queue WHERE type = 1 AND name = ANY(@names)", ("names", queues.ToArray())));
        }

        await MessagingDb.CountAsync(
            ConnectionString,
            "WITH m AS (INSERT INTO transport.message (transport_message_id) VALUES (gen_random_uuid()) RETURNING transport_message_id), " +
            "d AS (INSERT INTO transport.message_delivery (transport_message_id, queue_id, priority, enqueue_time, delivery_count, max_delivery_count) " +
            "SELECT m.transport_message_id, q.id, 100, now(), 0, 10 FROM m, transport.queue q WHERE q.type = 1 AND q.name = 'BundleZip' RETURNING 1) SELECT count(*) FROM d");

        await using var onRabbitMq = NewMessagingHost(rabbitMq: await NewVirtualHostAsync());
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => StartupMigrations.MigrateAllAsync(
            onRabbitMq.Services, onRabbitMq.Services.GetRequiredService<IConfiguration>(), TestContext.Current.CancellationToken));

        Assert.Contains("1 messages (BundleZip: 1)", refused.Message, StringComparison.Ordinal);
    }
}
