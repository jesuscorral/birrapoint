using System.Text.Json;
using BirraPoint.Common.Domain;
using BirraPoint.Common.Messaging;
using BirraPoint.Common.Persistence;
using BirraPoint.Publication.Domain;
using BirraPoint.Publication.Persistence;
using BuildingBlocks.Jobs;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Publication.Dispatch.Jobs;

/// <summary>Payload the legacy queue stored for a <c>SendResultEmail</c> job.</summary>
internal sealed record SendResultEmailPayload(Guid ParticipantId);

/// <summary>Payload the legacy queue stored for a <c>RefreshResults</c> job.</summary>
internal sealed record RefreshResultsPayload(Guid BeerEntryId);

/// <summary>
/// Shared by the forwarders that drain a legacy job into the new consumers: publishes the message through the shared outbox and
/// commits it, so work pending at deployment still runs there (FR-142, ADR-0047). Nothing enqueues these jobs any more. A job
/// an instance of the previous version queued after this version's backfill finds no state row, so the forwarder creates the
/// row the consumer needs first (the unique keys make a concurrent creation fail and retry).
/// </summary>
internal abstract class LegacyJobForwarder(PublicationDbContext dbContext, IOutboxPublisher background, MessagingDbContext messaging)
{
    protected PublicationDbContext Db => dbContext;

    protected async Task<ResultsPipeline> EnsurePipelineAsync(Guid competitionId, CancellationToken cancellationToken)
    {
        var pipeline = await dbContext.ResultsPipelines.FirstOrDefaultAsync(p => p.CompetitionId == competitionId, cancellationToken);
        if (pipeline is null)
        {
            pipeline = ResultsPipeline.Start(competitionId);
            dbContext.ResultsPipelines.Add(pipeline);
        }

        return pipeline;
    }

    protected async Task PublishAsync<T>(T message, CancellationToken cancellationToken)
        where T : class
    {
        await background.PublishAsync(message, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await messaging.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>Drains a legacy <c>GeneratePdfs</c> job into <see cref="GeneratePdfsConsumer"/>.</summary>
internal sealed class GeneratePdfsForwarder(PublicationDbContext dbContext, IOutboxPublisher background, MessagingDbContext messaging)
    : LegacyJobForwarder(dbContext, background, messaging), IJobHandler
{
    public string Type => DispatchJobType.GeneratePdfs;

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        await EnsurePipelineAsync(job.GroupKey, cancellationToken);
        await PublishAsync(new GeneratePdfs(job.GroupKey), cancellationToken);
    }
}

/// <summary>Drains a legacy <c>BundleZip</c> job into <see cref="BundleZipConsumer"/>. The legacy job only existed once the
/// sheets were generated, so a pipeline row created here starts with its sheets complete.</summary>
internal sealed class BundleZipForwarder(PublicationDbContext dbContext, IOutboxPublisher background, MessagingDbContext messaging)
    : LegacyJobForwarder(dbContext, background, messaging), IJobHandler
{
    public string Type => DispatchJobType.BundleZip;

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        var pipeline = await EnsurePipelineAsync(job.GroupKey, cancellationToken);
        if (pipeline.SheetsStatus != DispatchStatus.Completed)
        {
            pipeline.CompleteSheets();
        }

        await PublishAsync(new BundleZip(job.GroupKey), cancellationToken);
    }
}

/// <summary>Drains a legacy <c>SendResultEmail</c> job into <see cref="SendResultEmailConsumer"/>, creating the delivery row when
/// the backfill has not.</summary>
internal sealed class SendResultEmailForwarder(PublicationDbContext dbContext, IOutboxPublisher background, MessagingDbContext messaging)
    : LegacyJobForwarder(dbContext, background, messaging), IJobHandler
{
    public string Type => DispatchJobType.SendResultEmail;

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        var payload = JsonSerializer.Deserialize<SendResultEmailPayload>(job.PayloadJson)
            ?? throw new InvalidOperationException($"DispatchJob {job.Id} has an empty SendResultEmail payload.");

        var exists = await Db.ResultEmailDeliveries.AnyAsync(
            d => d.CompetitionId == job.GroupKey && d.ParticipantId == payload.ParticipantId, cancellationToken);
        if (!exists)
        {
            Db.ResultEmailDeliveries.Add(ResultEmailDelivery.Create(job.GroupKey, payload.ParticipantId));
        }

        await PublishAsync(new SendResultEmail(job.GroupKey, payload.ParticipantId), cancellationToken);
    }
}

/// <summary>Drains a legacy <c>RefreshResults</c> job into <see cref="RefreshResultsConsumer"/>.</summary>
internal sealed class RefreshResultsForwarder(PublicationDbContext dbContext, IOutboxPublisher background, MessagingDbContext messaging)
    : LegacyJobForwarder(dbContext, background, messaging), IJobHandler
{
    public string Type => DispatchJobType.RefreshResults;

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        var payload = JsonSerializer.Deserialize<RefreshResultsPayload>(job.PayloadJson)
            ?? throw new InvalidOperationException($"DispatchJob {job.Id} has an empty RefreshResults payload.");

        await PublishAsync(new RefreshResults(job.GroupKey, payload.BeerEntryId), cancellationToken);
    }
}
