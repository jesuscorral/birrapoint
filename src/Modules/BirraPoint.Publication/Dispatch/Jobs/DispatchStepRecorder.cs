using BirraPoint.Common.Messaging;
using BirraPoint.Common.Persistence;
using BirraPoint.Publication.Dispatch.Shared;
using BirraPoint.Publication.Domain;
using BirraPoint.Publication.Persistence;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace BirraPoint.Publication.Dispatch.Jobs;

/// <summary>The two pipeline steps that keep a status on the pipeline row.</summary>
internal enum PipelineStep
{
    Sheets,
    Archive,
}

/// <summary>
/// The status a pipeline consumer must keep across a failed attempt (ADR-0047): <c>Running</c> when an attempt starts and the
/// failed attempt, each in a transaction of its own through <see cref="IIsolatedWriter"/> and pushed to the organizers once
/// committed (FR-138). Each write locks the row (<c>FOR UPDATE</c>) and re-checks its status under the lock, so a duplicate
/// consumer that completed the stage meanwhile is never overwritten and nothing is pushed for a skipped write. Waiting on
/// ANOTHER consumer's lock is expected; callers must never invoke it while their own transaction has touched the row (it
/// would wait on that lock forever), so the failure path wraps the external work only and the success write follows it.
/// </summary>
internal sealed class DispatchStepRecorder(IIsolatedWriter isolatedWriter, IOptions<MessagingOptions> messagingOptions)
{
    public Task StartStepAsync(Guid competitionId, PipelineStep step) =>
        isolatedWriter.RunAsync(
            async (services, ct) =>
            {
                var dbContext = services.GetRequiredService<PublicationDbContext>();
                await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
                var pipeline = await dbContext.LockPipelineAsync(competitionId, ct);
                if (pipeline is null || StatusOf(pipeline, step) is not (DispatchStatus.Pending or DispatchStatus.Running))
                {
                    return;
                }

                if (step == PipelineStep.Sheets)
                {
                    pipeline.StartSheets();
                }
                else
                {
                    pipeline.StartArchive();
                }

                await dbContext.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                services.GetRequiredService<DispatchProgressNotifier>().Notify(competitionId, JobType(step), DispatchStatus.Running);
            },
            CancellationToken.None);

    public Task RecordStepFailureAsync(ConsumeContext context, Guid competitionId, PipelineStep step, Exception error)
    {
        var attempt = BackgroundAttempt.From(context, messagingOptions.Value);
        return isolatedWriter.RunAsync(
            async (services, ct) =>
            {
                var dbContext = services.GetRequiredService<PublicationDbContext>();
                await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
                var pipeline = await dbContext.LockPipelineAsync(competitionId, ct);
                if (pipeline is null || StatusOf(pipeline, step) != DispatchStatus.Running)
                {
                    return;
                }

                if (step == PipelineStep.Sheets)
                {
                    pipeline.RecordSheetsFailure(attempt.IsFinal);
                }
                else
                {
                    pipeline.RecordArchiveFailure(attempt.IsFinal);
                }

                await dbContext.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                services.GetRequiredService<DispatchProgressNotifier>().Notify(
                    competitionId, JobType(step), attempt.IsFinal ? DispatchStatus.Failed : DispatchStatus.Pending, error.Message);
            },
            CancellationToken.None);
    }

    public Task StartDeliveryAsync(Guid competitionId, Guid participantId) =>
        isolatedWriter.RunAsync(
            async (services, ct) =>
            {
                var dbContext = services.GetRequiredService<PublicationDbContext>();
                await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
                var delivery = await LockDeliveryAsync(dbContext, competitionId, participantId, ct);
                if (delivery is not { Status: DispatchStatus.Pending or DispatchStatus.Running })
                {
                    return;
                }

                delivery.StartAttempt();
                await dbContext.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                services.GetRequiredService<DispatchProgressNotifier>().Notify(competitionId, nameof(SendResultEmail), DispatchStatus.Running);
            },
            CancellationToken.None);

    public Task RecordDeliveryFailureAsync(ConsumeContext context, Guid competitionId, Guid participantId, Exception error)
    {
        var attempt = BackgroundAttempt.From(context, messagingOptions.Value);
        return isolatedWriter.RunAsync(
            async (services, ct) =>
            {
                var dbContext = services.GetRequiredService<PublicationDbContext>();
                await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
                var delivery = await LockDeliveryAsync(dbContext, competitionId, participantId, ct);
                if (delivery is not { Status: DispatchStatus.Running })
                {
                    return;
                }

                delivery.RecordFailedAttempt(error.Message, attempt.IsFinal);
                await dbContext.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                services.GetRequiredService<DispatchProgressNotifier>().Notify(
                    competitionId, nameof(SendResultEmail), delivery.Status, delivery.LastError);
            },
            CancellationToken.None);
    }

    private static Task<ResultEmailDelivery?> LockDeliveryAsync(
        PublicationDbContext dbContext, Guid competitionId, Guid participantId, CancellationToken cancellationToken) =>
        dbContext.ResultEmailDeliveries
            .FromSqlInterpolated($"""
                SELECT * FROM publication."ResultEmailDeliveries"
                WHERE "CompetitionId" = {competitionId} AND "ParticipantId" = {participantId} FOR UPDATE
                """)
            .SingleOrDefaultAsync(cancellationToken);

    private static DispatchStatus StatusOf(ResultsPipeline pipeline, PipelineStep step) =>
        step == PipelineStep.Sheets ? pipeline.SheetsStatus : pipeline.ArchiveStatus;

    private static string JobType(PipelineStep step) => step == PipelineStep.Sheets ? nameof(GeneratePdfs) : nameof(BundleZip);
}
