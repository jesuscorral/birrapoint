using BirraPoint.Common.Messaging;
using BirraPoint.Contracts.Organization;
using BirraPoint.Publication.Dispatch.Shared;
using BirraPoint.Publication.Domain;
using BirraPoint.Publication.Persistence;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Publication.Dispatch.Jobs;

/// <summary>
/// FR-040/FR-041: builds the results archive, then under the pipeline row lock marks it complete, creates the missing
/// <see cref="ResultEmailDelivery"/> rows, publishes one <see cref="SendResultEmail"/> per new delivery and one
/// <see cref="RefreshResults"/> per entry corrected while the archive was not built (FR-139), all in one transaction. A repeat
/// of the message under a new id finds the archive complete and does nothing.
/// </summary>
internal sealed class BundleZipConsumer(
    PublicationDbContext dbContext,
    ICompetitionAccess competitionAccess,
    IResultRecipients resultRecipients,
    ResultsArchiveBuilder archiveBuilder,
    DispatchStepRecorder recorder,
    DispatchProgressNotifier notifier,
    IOutboxPublisher background) : IConsumer<BundleZip>
{
    public async Task Consume(ConsumeContext<BundleZip> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var cancellationToken = context.CancellationToken;
        var competitionId = context.Message.CompetitionId;

        var stages = await dbContext.ResultsPipelines
            .AsNoTracking()
            .Where(p => p.CompetitionId == competitionId)
            .Select(p => new { p.SheetsStatus, p.ArchiveStatus })
            .FirstOrDefaultAsync(cancellationToken);
        if (stages is not { SheetsStatus: DispatchStatus.Completed, ArchiveStatus: DispatchStatus.Pending or DispatchStatus.Running }
            || await competitionAccess.GetAsync(competitionId, cancellationToken) is null)
        {
            return;
        }

        await recorder.StartStepAsync(competitionId, PipelineStep.Archive);

        byte[] zipBytes;
        IReadOnlyList<ResultRecipient> recipients;
        try
        {
            zipBytes = await archiveBuilder.CreateZipAsync(competitionId, cancellationToken);
            recipients = await resultRecipients.GetRecipientsAsync(competitionId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await recorder.RecordStepFailureAsync(context, competitionId, PipelineStep.Archive, ex);
            throw;
        }

        var pipeline = await dbContext.LockPipelineAsync(competitionId, cancellationToken);
        if (pipeline is not { ArchiveStatus: DispatchStatus.Pending or DispatchStatus.Running })
        {
            return;
        }

        await archiveBuilder.StoreAsync(competitionId, zipBytes, cancellationToken);
        var pendingRefreshes = pipeline.CompleteArchive();

        var deliveredTo = (await dbContext.ResultEmailDeliveries
                .Where(d => d.CompetitionId == competitionId)
                .Select(d => d.ParticipantId)
                .ToListAsync(cancellationToken))
            .ToHashSet();
        foreach (var participantId in recipients.Select(r => r.ParticipantId).Where(deliveredTo.Add))
        {
            dbContext.ResultEmailDeliveries.Add(ResultEmailDelivery.Create(competitionId, participantId));
            await background.PublishAsync(new SendResultEmail(competitionId, participantId), cancellationToken);
        }

        foreach (var beerEntryId in pendingRefreshes)
        {
            await background.PublishAsync(new RefreshResults(competitionId, beerEntryId), cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        notifier.Notify(competitionId, nameof(BundleZip), DispatchStatus.Completed);
    }
}
