using BirraPoint.Common.Messaging;
using BirraPoint.Contracts.Catalog;
using BirraPoint.Contracts.Judging;
using BirraPoint.Contracts.Organization;
using BirraPoint.Publication.Dispatch.Shared;
using BirraPoint.Publication.Domain;
using BirraPoint.Publication.Persistence;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Publication.Dispatch.Jobs;

/// <summary>
/// FR-036/FR-040: renders one <see cref="GeneratedScoreSheet"/> per entry of the competition (upsert by entry, so a replay never
/// duplicates rows), marks the sheets complete and publishes <see cref="BundleZip"/> in the same transaction (FR-136).
/// </summary>
/// <remarks>
/// The messages of the pipeline are consumed on separate endpoints in parallel and may repeat under new ids, so every step
/// is a no-op unless its stage is still open: a duplicate that rendered while another completed the stage re-checks it under the
/// row lock and writes nothing. Rendering (the failing part) runs before the lock, so its failed attempt can be recorded
/// in a transaction of its own without waiting on this one (ADR-0047).
/// </remarks>
internal sealed class GeneratePdfsConsumer(
    PublicationDbContext dbContext,
    ICompetitionAccess competitionAccess,
    IResultRecipients resultRecipients,
    IStyleCatalog styleCatalog,
    IStoredEvaluations storedEvaluations,
    DispatchStepRecorder recorder,
    DispatchProgressNotifier notifier,
    IOutboxPublisher background) : IConsumer<GeneratePdfs>
{
    public async Task Consume(ConsumeContext<GeneratePdfs> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var cancellationToken = context.CancellationToken;
        var competitionId = context.Message.CompetitionId;

        var status = await dbContext.ResultsPipelines
            .AsNoTracking()
            .Where(p => p.CompetitionId == competitionId)
            .Select(p => (DispatchStatus?)p.SheetsStatus)
            .FirstOrDefaultAsync(cancellationToken);
        if (status is not (DispatchStatus.Pending or DispatchStatus.Running))
        {
            return;
        }

        var competition = await competitionAccess.GetAsync(competitionId, cancellationToken);
        if (competition is null)
        {
            return;
        }

        await recorder.StartStepAsync(competitionId, PipelineStep.Sheets);

        List<(Guid EntryId, byte[] PdfBytes)> rendered;
        try
        {
            rendered = await RenderAsync(competition.Name, competitionId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await recorder.RecordStepFailureAsync(context, competitionId, PipelineStep.Sheets, ex);
            throw;
        }

        var pipeline = await dbContext.LockPipelineAsync(competitionId, cancellationToken);
        if (pipeline is not { SheetsStatus: DispatchStatus.Pending or DispatchStatus.Running })
        {
            return;
        }

        var entryIds = rendered.Select(r => r.EntryId).ToList();
        var existing = await dbContext.GeneratedScoreSheets
            .Where(s => entryIds.Contains(s.BeerEntryId))
            .ToDictionaryAsync(s => s.BeerEntryId, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        foreach (var (entryId, pdfBytes) in rendered)
        {
            if (existing.TryGetValue(entryId, out var sheet))
            {
                sheet.PdfBytes = pdfBytes;
                sheet.GeneratedAt = now;
            }
            else
            {
                dbContext.GeneratedScoreSheets.Add(new GeneratedScoreSheet { BeerEntryId = entryId, PdfBytes = pdfBytes, GeneratedAt = now });
            }
        }

        pipeline.CompleteSheets();
        await background.PublishAsync(new BundleZip(competitionId), cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        notifier.Notify(competitionId, nameof(GeneratePdfs), DispatchStatus.Completed);
    }

    private async Task<List<(Guid EntryId, byte[] PdfBytes)>> RenderAsync(
        string competitionName, Guid competitionId, CancellationToken cancellationToken)
    {
        var entries = await resultRecipients.GetEntriesAsync(competitionId, cancellationToken);
        var styleByCode = await styleCatalog.GetByCodesAsync(
            entries.Select(e => e.StyleCode).Distinct(StringComparer.Ordinal).ToList(), cancellationToken);
        var evaluationsByEntry = await storedEvaluations.GetByEntriesAsync(
            entries.Select(e => e.EntryId).ToList(), cancellationToken);

        return entries
            .Select(entry => (entry.EntryId, ScoreSheetRenderer.Render(
                competitionName, entry, styleByCode[entry.StyleCode], evaluationsByEntry[entry.EntryId])))
            .ToList();
    }
}
