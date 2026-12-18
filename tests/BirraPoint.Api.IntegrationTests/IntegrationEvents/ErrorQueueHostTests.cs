using System.Collections.Concurrent;
using System.Net;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Common.Domain;
using BirraPoint.Contracts.Judging.IntegrationEvents;
using BirraPoint.Contracts.Organization;
using BuildingBlocks.Jobs;
using MassTransit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

/// <summary>
/// A consumer that keeps failing, in the real host, is retried and then its message moves to the endpoint's
/// <c>_error</c> queue with one error log that names the message type, id and queue and never the body (FR-126, SC-041);
/// a message type the endpoint has no consumer for is kept in <c>_skipped</c>. The failing consumer is a real module
/// consumer (Publication's refresh reaction) whose job queue is made to fail for one competition. The retry policy is
/// shortened through <c>Messaging:Retry</c> so the scenario runs in seconds (R-108-5).
/// </summary>
public sealed class ErrorQueueHostTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private const int Attempts = 3;
    private const string CorrectedEntity = "judging.evaluation-corrected";
    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(30);

    internal sealed record UnconsumedProbe(Guid Id);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Logger(Entries);

        public void Dispose()
        {
        }

        private sealed class Logger(ConcurrentQueue<(LogLevel, string)> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                entries.Enqueue((logLevel, formatter(state, exception)));
        }
    }

    /// <summary>The competition whose refresh job cannot be staged, set once the test created it.</summary>
    private sealed class Poison
    {
        public Guid CompetitionId;
        public int Failures;
    }

    /// <summary>Fails every attempt to stage a refresh job for the poison competition and counts the attempts.</summary>
    private sealed class PoisonJobQueue(IJobQueue inner, Poison poison) : IJobQueue
    {
        public Task EnqueueAsync(Guid groupKey, string type, object payload, CancellationToken cancellationToken = default) =>
            inner.EnqueueAsync(groupKey, type, payload, cancellationToken);

        public void Stage(Guid groupKey, string type, object payload)
        {
            if (groupKey == poison.CompetitionId && type == DispatchJobType.RefreshResults)
            {
                Interlocked.Increment(ref poison.Failures);
                throw new InvalidOperationException("job queue unavailable");
            }

            inner.Stage(groupKey, type, payload);
        }
    }

    private MessagingHost NewFailingHost(CapturingLoggerProvider logs, Poison poison) =>
        NewMessagingHost(
            settings: new Dictionary<string, string?>
            {
                ["Messaging:Retry:Attempts"] = Attempts.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["Messaging:Retry:MinInterval"] = "00:00:00.2",
                ["Messaging:Retry:MaxInterval"] = "00:00:00.5",
                ["Messaging:Retry:Delta"] = "00:00:00.2",
            },
            configureServices: services =>
            {
                var original = services.Single(d => d.ServiceType == typeof(IJobQueue));
                services.Remove(original);
                services.AddScoped<IJobQueue>(sp => new PoisonJobQueue(
                    (IJobQueue)ActivatorUtilities.CreateInstance(sp, original.ImplementationType!), poison));
                services.AddLogging(logging => logging.AddProvider(logs));
            });

    /// <summary>A finalized competition, so the refresh reaction has something to refresh.</summary>
    private static async Task<Guid> SeedFinalizedCompetitionAsync(MessagingHost host, HttpClient organizer)
    {
        var competitionId = await CreateCompetitionAsync(organizer, "ErrorQueue");
        await SeedCompetitionStateAsync(host.Services, competitionId, CompetitionState.Finalized);
        return competitionId;
    }

    [Fact]
    public async Task AnAlwaysFailingConsumerMovesTheMessageToItsErrorQueueWithOneLogThatNamesTypeIdAndQueueButNotTheBody()
    {
        using var logs = new CapturingLoggerProvider();
        var poison = new Poison();
        await using var host = NewFailingHost(logs, poison);
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var competitionId = await SeedFinalizedCompetitionAsync(host, organizer);
        poison.CompetitionId = competitionId;
        var secretEntryId = Guid.NewGuid();
        var secretEvaluationId = Guid.NewGuid();
        var messageId = Guid.NewGuid();

        await PublishWithIdAsync(host.Services, new EvaluationCorrected(competitionId, secretEntryId, secretEvaluationId), messageId);

        var errorQueues = await EventualAssert.ValueAsync(
            () => MassTransitDb.QueuesHoldingAsync(ConnectionString, messageId, "_error"),
            queues => queues.Count > 0, "message moved to an error queue", Slow);
        var errorQueue = Assert.Single(errorQueues);
        Assert.Equal(Attempts, poison.Failures);

        var queue = errorQueue[..^"_error".Length];
        var error = Assert.Single(
            logs.Entries, e => e.Level >= LogLevel.Error && e.Message.Contains(messageId.ToString(), StringComparison.Ordinal));
        Assert.Contains(nameof(EvaluationCorrected), error.Message, StringComparison.Ordinal);
        Assert.Contains(queue, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(logs.Entries, e =>
            e.Message.Contains(secretEntryId.ToString(), StringComparison.OrdinalIgnoreCase)
            || e.Message.Contains(secretEvaluationId.ToString(), StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, await MessagingDb.JobCountAsync(ConnectionString, competitionId, DispatchJobType.RefreshResults));
    }

    [Fact]
    public async Task OtherMessagesAreStillDeliveredWhileAFailingOneSitsInTheErrorQueue()
    {
        using var logs = new CapturingLoggerProvider();
        var poison = new Poison();
        await using var host = NewFailingHost(logs, poison);
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var poisonCompetitionId = await SeedFinalizedCompetitionAsync(host, organizer);
        poison.CompetitionId = poisonCompetitionId;
        var poisonMessageId = Guid.NewGuid();
        await PublishWithIdAsync(host.Services, new EvaluationCorrected(poisonCompetitionId, Guid.NewGuid(), Guid.NewGuid()), poisonMessageId);

        var closed = await SeedClosedCompetitionAsync(host.Factory, organizer, "AfterError");
        Assert.Equal(HttpStatusCode.OK, (await TransitionAsync(organizer, closed.CompetitionId, "Finalized")).StatusCode);

        await EventualAssert.EqualAsync(
            1L, () => MessagingDb.JobCountAsync(ConnectionString, closed.CompetitionId, DispatchJobType.GeneratePdfs),
            "the finalize message was delivered", Slow);
        await EventualAssert.TrueAsync(
            async () => (await MassTransitDb.QueuesHoldingAsync(ConnectionString, poisonMessageId, "_error")).Count == 1,
            "the failing message sits in its error queue", Slow);
    }

    [Fact]
    public async Task AMessageTypeTheEndpointHasNoConsumerForIsKeptInTheSkippedQueue()
    {
        await using var host = NewMessagingHost();
        _ = host.Services;
        var queue = await MassTransitDb.ConsumerQueueOfAsync(ConnectionString, CorrectedEntity);
        var messageId = Guid.NewGuid();

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var endpoint = await scope.ServiceProvider.GetRequiredService<IBus>().GetSendEndpoint(new Uri($"queue:{queue}"));
            await endpoint.Send(new UnconsumedProbe(messageId), context => context.MessageId = messageId, TestContext.Current.CancellationToken);
        }

        var skipped = await EventualAssert.ValueAsync(
            () => MassTransitDb.QueuesHoldingAsync(ConnectionString, messageId, "_skipped"),
            queues => queues.Count > 0, "message moved to the skipped queue", Slow);
        Assert.Equal([$"{queue}_skipped"], skipped);
        Assert.Empty(await MassTransitDb.QueuesHoldingAsync(ConnectionString, messageId, "_error"));
        Assert.Equal(0, await MassTransitDb.PendingDeliveriesAsync(ConnectionString, messageId));
    }
}
