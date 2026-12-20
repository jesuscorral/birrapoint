using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;

namespace BirraPoint.Api.IntegrationTests.Modules.Publication.Dispatch;

/// <summary>
/// Queues are named after the consumer type, so renaming a consumer moves its receive queue and strands the messages waiting in
/// the old one when the application is redeployed (FR-142). The two integration-event consumers that existed before the results
/// pipeline moved to the bus keep the queue names they always had.
/// </summary>
public sealed class ConsumerQueueNameTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private async Task<IReadOnlyList<string>> QueuesBoundToAsync(string topicEntity)
    {
        var queues = new List<string>();
        await using var connection = await MessagingDb.OpenAsync(ConnectionString);
        await using var command = new Npgsql.NpgsqlCommand(
            "SELECT q.name FROM transport.topic t " +
            "JOIN transport.queue_subscription s ON s.source_id = t.id " +
            "JOIN transport.queue q ON q.id = s.destination_id " +
            "WHERE t.name ILIKE @topic AND q.type = 1 ORDER BY q.name", connection);
        command.Parameters.AddWithValue("topic", $"%{topicEntity}%");
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            queues.Add(reader.GetString(0));
        }

        return queues;
    }

    [Fact]
    public async Task TheCompetitionFinalizedConsumerKeepsItsOriginalReceiveQueue()
    {
        await using var host = NewMessagingHost();
        _ = host.Services;

        Assert.Contains("StageGeneratePdfsOnCompetitionFinalized", await QueuesBoundToAsync("organization.competition-finalized"));
    }

    [Fact]
    public async Task TheEvaluationCorrectedConsumerKeepsItsOriginalReceiveQueue()
    {
        await using var host = NewMessagingHost();
        _ = host.Services;

        Assert.Contains("StageRefreshOnEvaluationCorrected", await QueuesBoundToAsync("judging.evaluation-corrected"));
    }
}
