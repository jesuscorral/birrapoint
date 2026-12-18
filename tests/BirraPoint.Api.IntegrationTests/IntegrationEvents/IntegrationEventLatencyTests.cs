using System.Diagnostics;
using System.Net;
using BirraPoint.Api.IntegrationTests.TestHost;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

/// <summary>
/// Delivery follows the commit through the shared outbox and the SQL transport without waiting for a periodic sweep
/// (SC-042): 95% of 50 table-judge changes show their Best of Show flag within one second of the originating commit.
/// The class runs alone: every host of the suite shares one database and so one set of transport queues, and the
/// consumers of hosts busy with other classes compete for the same messages, which inflates the latency measured here
/// (about 160 ms median alone, up to 2.7 s while other classes run).
/// </summary>
[Collection(Name)]
public sealed class IntegrationEventLatencyTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    internal const string Name = "Messaging latency";

    private const int Changes = 50;
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task TableJudgeChangesShowTheirBosFlagWithinOneSecondAtP95OverFiftyPublishes()
    {
        await using var messaging = NewMessagingHost();
        var host = messaging.Factory;
        using var organizer = OrganizerClient(host, NewOrganizerSub());
        var services = host.Services;
        var competitionId = await CreateCompetitionAsync(organizer);

        var sampleParticipantId = await SeedParticipantAsync(services, competitionId, "Sample Brewer", NewEmail("sample"));
        var sampleEntryId = await SeedEntryAsync(services, competitionId, sampleParticipantId, "Sample Brew");
        var bystanderJudgeId = await SeedJudgeAsync(services, competitionId, NewEmail("bystander"));
        var tableName = $"Table {Guid.NewGuid():N}";
        var tableId = await ReadIdAsync(await CreateTableAsync(organizer, competitionId, tableName, [bystanderJudgeId], [sampleEntryId]));

        // One judge per change, each owning an entry that the change must flag.
        var changes = new List<(Guid JudgeId, Guid EntryId)>();
        for (var i = 0; i < Changes + 1; i++)
        {
            var email = NewEmail($"judge{i}");
            var participantId = await SeedParticipantAsync(services, competitionId, $"Owner {i}", email);
            changes.Add((await SeedJudgeAsync(services, competitionId, email), await SeedEntryAsync(services, competitionId, participantId, $"Owned {i}")));
        }

        // The first change is a warm-up (JIT, connection pool, first dispatcher sweep): it is not measured.
        var latencies = new List<TimeSpan>();
        for (var i = 0; i < changes.Count; i++)
        {
            var (judgeId, entryId) = changes[i];
            var response = await UpdateTableAsync(organizer, competitionId, tableId, tableName, [bystanderJudgeId, judgeId], [sampleEntryId]);
            var committed = Stopwatch.StartNew(); // the response is sent after the commit
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            while (!await IsNotValidForBosAsync(services, entryId))
            {
                Assert.True(committed.Elapsed < EventualAssert.DefaultTimeout, $"Flag of change {i} not visible after {committed.Elapsed}.");
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }

            if (i > 0)
            {
                latencies.Add(committed.Elapsed);
            }
        }

        var p95 = latencies.Order().ElementAt((int)Math.Ceiling(0.95 * latencies.Count) - 1);
        Assert.True(p95 <= Budget, $"p95 commit-to-flag was {p95}, budget {Budget}.");
    }
}

/// <summary>Not run in parallel with any other test class.</summary>
[CollectionDefinition(IntegrationEventLatencyTests.Name, DisableParallelization = true)]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal",
    Justification = "xUnit requires collection definition classes to be public (xUnit1027).")]
public sealed class MessagingLatencyGroup;
