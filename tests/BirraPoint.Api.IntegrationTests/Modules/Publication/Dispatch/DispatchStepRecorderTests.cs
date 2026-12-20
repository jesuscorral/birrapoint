using System.Reflection;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.Persistence;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Contracts.Organization;
using BirraPoint.Publication.Dispatch.Jobs;
using BuildingBlocks.Jobs;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace BirraPoint.Api.IntegrationTests.Modules.Publication.Dispatch;

/// <summary>
/// <c>DispatchStepRecorder</c> writes a step's start and failed attempt in a transaction of its own (ADR-0047) while a duplicate
/// message may be finishing the same stage: a failure write must never overwrite a stage that a duplicate completed under the
/// pipeline row lock, and a start that finds the stage or delivery already <c>Completed</c> is a no-op that pushes nothing.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
    Justification = "Test-only: SQL text is a fixed literal of this class, values are parameters.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "DispatchProxy needs an accessible proxy type.")]
public sealed class DispatchStepRecorderTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private static readonly TimeSpan LockWait = TimeSpan.FromSeconds(10);

    // ---- A failure write racing a duplicate that commits Completed ---------------------------------

    [Fact]
    public async Task AFailedAttemptNeverOverwritesASheetsStageACompetingConsumerCompleted()
    {
        await using var host = NewMessagingHost();
        var competitionId = Guid.NewGuid();
        await DispatchDb.SeedPipelineAsync(ConnectionString, competitionId, "Running", "Pending");

        await RaceAgainstCompletionAsync(
            host,
            lockAndComplete: """
                SELECT 1 FROM publication."ResultsPipelines" WHERE "CompetitionId" = @id FOR UPDATE;
                UPDATE publication."ResultsPipelines" SET "SheetsStatus" = 'Completed', "UpdatedAt" = now() WHERE "CompetitionId" = @id
                """,
            competitionId,
            failureWrite: recorder => recorder.RecordStepFailureAsync(
                FirstAttemptContext(), competitionId, PipelineStep.Sheets, new InvalidOperationException("render failed")));

        var pipeline = Expect.NotNull(await DispatchDb.PipelineAsync(ConnectionString, competitionId));
        Assert.Equal("Completed", pipeline.SheetsStatus);
    }

    [Fact]
    public async Task AFailedAttemptNeverOverwritesAnArchiveStageACompetingConsumerCompleted()
    {
        await using var host = NewMessagingHost();
        var competitionId = Guid.NewGuid();
        await DispatchDb.SeedPipelineAsync(ConnectionString, competitionId, "Completed", "Running");

        await RaceAgainstCompletionAsync(
            host,
            lockAndComplete: """
                SELECT 1 FROM publication."ResultsPipelines" WHERE "CompetitionId" = @id FOR UPDATE;
                UPDATE publication."ResultsPipelines" SET "ArchiveStatus" = 'Completed', "UpdatedAt" = now() WHERE "CompetitionId" = @id
                """,
            competitionId,
            failureWrite: recorder => recorder.RecordStepFailureAsync(
                FirstAttemptContext(), competitionId, PipelineStep.Archive, new InvalidOperationException("zip failed")));

        var pipeline = Expect.NotNull(await DispatchDb.PipelineAsync(ConnectionString, competitionId));
        Assert.Equal("Completed", pipeline.ArchiveStatus);
    }

    [Fact]
    public async Task AFailedAttemptNeverOverwritesADeliveryACompetingConsumerCompleted()
    {
        await using var host = NewMessagingHost();
        var competitionId = Guid.NewGuid();
        var participantId = Guid.NewGuid();
        await DispatchDb.SeedDeliveryAsync(ConnectionString, competitionId, participantId, "Running", attempts: 1);

        await RaceAgainstCompletionAsync(
            host,
            lockAndComplete: """
                SELECT 1 FROM publication."ResultEmailDeliveries" WHERE "CompetitionId" = @id FOR UPDATE;
                UPDATE publication."ResultEmailDeliveries" SET "Status" = 'Completed', "SentAt" = now(), "UpdatedAt" = now() WHERE "CompetitionId" = @id
                """,
            competitionId,
            failureWrite: recorder => recorder.RecordDeliveryFailureAsync(
                FirstAttemptContext(), competitionId, participantId, new InvalidOperationException("smtp down")));

        var delivery = Expect.NotNull(await DispatchDb.DeliveryAsync(ConnectionString, competitionId, participantId));
        Assert.Equal("Completed", delivery.Status);
        Assert.NotNull(delivery.SentAt);
    }

    /// <summary>
    /// Deterministic interleaving: a second connection locks the row and completes it without committing; the failure write
    /// reads the committed <c>Running</c> state and its write waits on that lock; only once Postgres reports the write waiting
    /// is the first transaction committed.
    /// </summary>
    private async Task RaceAgainstCompletionAsync(
        MessagingHost host, string lockAndComplete, Guid competitionId, Func<DispatchStepRecorder, Task> failureWrite)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var recorder = scope.ServiceProvider.GetRequiredService<DispatchStepRecorder>();

        await using var connection = await MessagingDb.OpenAsync(ConnectionString);
        await using var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using (var command = new NpgsqlCommand(lockAndComplete, connection, transaction))
        {
            command.Parameters.AddWithValue("id", competitionId);
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        var write = failureWrite(recorder);
        await EventualAssert.TrueAsync(
            async () => await WaitingOnRowLockAsync() > 0 || write.IsCompleted,
            "the failure write is waiting on the row lock held by the competing consumer", LockWait);

        await transaction.CommitAsync(TestContext.Current.CancellationToken);
        await write;
    }

    private async Task<long> WaitingOnRowLockAsync() =>
        await MessagingDb.CountAsync(
            ConnectionString,
            "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' " +
            "AND pid <> pg_backend_pid() AND (query ILIKE '%ResultsPipelines%' OR query ILIKE '%ResultEmailDeliveries%')");

    // ---- Starting a step whose stage a duplicate already completed ---------------------------------

    [Fact]
    public async Task StartingASheetsStageThatIsAlreadyCompletedIsANoOpWithoutARunningPush()
    {
        await using var host = NewMessagingHost();
        var organizerSub = NewOrganizerSub();
        using var organizer = OrganizerClient(host.Factory, organizerSub);
        var competitionId = await CreateCompetitionAsync(organizer, "StartDone");
        await DispatchDb.SeedPipelineAsync(ConnectionString, competitionId, "Completed", "Pending");
        await using var hub = await HubTestClient.ConnectAsync(host.Factory.Server, TestJwtIssuer.IssueToken(organizerSub, null, "ORGANIZER"));
        await hub.InvokeAsync("JoinCompetitionAsOrganizer", competitionId);
        await using var scope = host.Services.CreateAsyncScope();
        var recorder = scope.ServiceProvider.GetRequiredService<DispatchStepRecorder>();

        await recorder.StartStepAsync(competitionId, PipelineStep.Sheets);

        var pipeline = Expect.NotNull(await DispatchDb.PipelineAsync(ConnectionString, competitionId));
        Assert.Equal("Completed", pipeline.SheetsStatus);
        Assert.Null(await hub.NextAsync("DispatchProgress", TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task StartingAnArchiveStageThatIsAlreadyCompletedIsANoOpWithoutARunningPush()
    {
        await using var host = NewMessagingHost();
        var organizerSub = NewOrganizerSub();
        using var organizer = OrganizerClient(host.Factory, organizerSub);
        var competitionId = await CreateCompetitionAsync(organizer, "StartArchiveDone");
        await DispatchDb.SeedPipelineAsync(ConnectionString, competitionId, "Completed", "Completed");
        await using var hub = await HubTestClient.ConnectAsync(host.Factory.Server, TestJwtIssuer.IssueToken(organizerSub, null, "ORGANIZER"));
        await hub.InvokeAsync("JoinCompetitionAsOrganizer", competitionId);
        await using var scope = host.Services.CreateAsyncScope();
        var recorder = scope.ServiceProvider.GetRequiredService<DispatchStepRecorder>();

        await recorder.StartStepAsync(competitionId, PipelineStep.Archive);

        var pipeline = Expect.NotNull(await DispatchDb.PipelineAsync(ConnectionString, competitionId));
        Assert.Equal("Completed", pipeline.ArchiveStatus);
        Assert.Null(await hub.NextAsync("DispatchProgress", TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task StartingADeliveryThatIsAlreadyCompletedIsANoOpWithoutARunningPush()
    {
        await using var host = NewMessagingHost();
        var organizerSub = NewOrganizerSub();
        using var organizer = OrganizerClient(host.Factory, organizerSub);
        var competitionId = await CreateCompetitionAsync(organizer, "StartDeliveryDone");
        var participantId = Guid.NewGuid();
        await DispatchDb.SeedDeliveryAsync(ConnectionString, competitionId, participantId, "Completed", attempts: 1);
        await using var hub = await HubTestClient.ConnectAsync(host.Factory.Server, TestJwtIssuer.IssueToken(organizerSub, null, "ORGANIZER"));
        await hub.InvokeAsync("JoinCompetitionAsOrganizer", competitionId);
        await using var scope = host.Services.CreateAsyncScope();
        var recorder = scope.ServiceProvider.GetRequiredService<DispatchStepRecorder>();

        await recorder.StartDeliveryAsync(competitionId, participantId);

        var delivery = Expect.NotNull(await DispatchDb.DeliveryAsync(ConnectionString, competitionId, participantId));
        Assert.Equal("Completed", delivery.Status);
        Assert.Null(await hub.NextAsync("DispatchProgress", TimeSpan.FromSeconds(2)));
    }

    // ---- A consume context of a first delivery attempt ---------------------------------------------

    /// <summary>A consume context that carries no retry state, which is how the library reports a first attempt; everything
    /// the recorder does not read answers with its default.</summary>
    private static ConsumeContext FirstAttemptContext() => DispatchProxy.Create<ConsumeContext, DefaultAnswers>();

    /// <summary>Answers every call with the default of its return type.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes",
        Justification = "Instantiated by DispatchProxy.Create.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1852:Seal internal types",
        Justification = "DispatchProxy generates a subclass.")]
    internal class DefaultAnswers : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var returnType = targetMethod?.ReturnType;
            if (returnType is null || returnType == typeof(void))
            {
                return null;
            }

            if (returnType == typeof(Task))
            {
                return Task.CompletedTask;
            }

            return returnType.IsValueType ? Activator.CreateInstance(returnType) : null;
        }
    }
}

/// <summary>
/// While legacy jobs drain, the job queue's observer must not announce progress for a forwarded Publication job: the organizers
/// see only what the consumer does (FR-138), so a legacy <c>GeneratePdfs</c> job yields exactly the consumer's <c>Running</c>
/// then <c>Completed</c>, and never a <c>Completed</c> before anything was rendered.
/// </summary>
public sealed class LegacyForwardedProgressTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private sealed record Push(string JobType, string Status);

    [Fact]
    public async Task ADrainedLegacyGeneratePdfsJobPushesOnlyTheConsumersRunningThenCompleted()
    {
        await using var host = NewMessagingHost();
        var organizerSub = NewOrganizerSub();
        using var organizer = OrganizerClient(host.Factory, organizerSub);
        var closed = await SeedClosedCompetitionAsync(host.Factory, organizer, "LegacyPush");
        Assert.True(await SeedCompetitionStateAsync(host.Services, closed.CompetitionId, CompetitionState.Finalized));
        await using var hub = await HubTestClient.ConnectAsync(host.Factory.Server, TestJwtIssuer.IssueToken(organizerSub, null, "ORGANIZER"));
        await hub.InvokeAsync("JoinCompetitionAsOrganizer", closed.CompetitionId);

        var jobId = await LegacyJobs.InsertAsync(ConnectionString, closed.CompetitionId, "GeneratePdfs", "Pending", ago: 1);
        host.Services.GetRequiredService<IJobWakeUp>().Signal();

        var pushes = new List<Push>();
        var sheetsAtFirstCompleted = -1L;
        var deadline = DateTime.UtcNow + EventualAssert.PipelineTimeout;
        while (!pushes.Any(p => p.JobType == "GeneratePdfs" && p.Status == "Completed") && DateTime.UtcNow < deadline)
        {
            var next = await hub.NextAsync("DispatchProgress", TimeSpan.FromSeconds(1));
            if (next is { } payload)
            {
                var push = new Push(payload.GetProperty("jobType").GetString()!, payload.GetProperty("status").GetString()!);
                pushes.Add(push);
                if (push is { JobType: "GeneratePdfs", Status: "Completed" })
                {
                    sheetsAtFirstCompleted = await DispatchDb.SheetCountAsync(ConnectionString, closed.CompetitionId);
                }
            }
        }

        // Let any further pushes of the same job arrive before judging the sequence.
        while (await hub.NextAsync("DispatchProgress", TimeSpan.FromSeconds(3)) is { } extra)
        {
            pushes.Add(new Push(extra.GetProperty("jobType").GetString()!, extra.GetProperty("status").GetString()!));
        }

        var generatePdfs = pushes.Where(p => p.JobType == "GeneratePdfs").Select(p => p.Status).ToArray();
        Assert.Equal(["Running", "Completed"], generatePdfs);
        Assert.True(sheetsAtFirstCompleted > 0, "GeneratePdfs was announced Completed before the consumer rendered any sheet.");
        Assert.Equal("Completed", (string)(await MessagingDb.ScalarAsync(
            ConnectionString, "SELECT \"Status\" FROM jobs.\"DispatchJobs\" WHERE \"Id\" = @id", ("id", jobId)))!);
    }
}
