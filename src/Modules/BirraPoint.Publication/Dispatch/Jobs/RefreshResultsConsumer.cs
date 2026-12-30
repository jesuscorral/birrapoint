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
/// FR-083/FR-139: after a correction on a finalized competition, regenerates that entry's score sheet if one exists and rebuilds the
/// results archive if one exists, so downloads show the corrected total. Participants are not emailed again.
/// It runs under the pipeline row lock: while the archive is not complete it only records the entry on the pipeline (no retry
/// attempt is used and nothing is polled) and <see cref="BundleZipConsumer"/> republishes it once the archive exists, so the
/// first generation can never overwrite the corrected files; once the archive is complete the refresh regenerates under the
/// same lock, which also keeps two refreshes from storing a stale archive over a newer one. A competition that is not
/// finalized, or has no pipeline yet (the pipeline then reads the corrected data itself), completes without effect.
/// No status is kept for a refresh, so a failure only propagates to the bus retry.
/// A stored archive proves the archive stage completed (the pipeline only stores it once complete): an application version that
/// still ran the earlier job chain during a rolling deployment can leave an archive next to a pipeline row that says otherwise,
/// or none. The row is then created or reconciled as completed under the lock, and the entries recorded as waiting are
/// republished like <see cref="BundleZipConsumer"/> does.
/// </summary>
internal sealed class RefreshResultsConsumer(
    PublicationDbContext dbContext,
    ICompetitionAccess competitionAccess,
    IResultRecipients resultRecipients,
    IStyleCatalog styleCatalog,
    IStoredEvaluations storedEvaluations,
    ResultsArchiveBuilder archiveBuilder,
    IOutboxPublisher background) : IConsumer<RefreshResults>
{
    public async Task Consume(ConsumeContext<RefreshResults> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var cancellationToken = context.CancellationToken;
        var competitionId = context.Message.CompetitionId;
        var beerEntryId = context.Message.BeerEntryId;

        var competition = await competitionAccess.GetAsync(competitionId, cancellationToken);
        if (competition is not { State: CompetitionState.Finalized })
        {
            return;
        }

        var archiveExists = await dbContext.ResultsArchives.AnyAsync(a => a.CompetitionId == competitionId, cancellationToken);
        if (archiveExists)
        {
            // Insert-if-missing: a concurrent insert of the same row is not an error.
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $@"INSERT INTO publication.""ResultsPipelines"" (""CompetitionId"", ""SheetsStatus"", ""ArchiveStatus"", ""CreatedAt"", ""UpdatedAt"")
                   VALUES ({competitionId}, {nameof(DispatchStatus.Completed)}, {nameof(DispatchStatus.Completed)}, now(), now())
                   ON CONFLICT (""CompetitionId"") DO NOTHING",
                cancellationToken);
        }

        var pipeline = await dbContext.LockPipelineAsync(competitionId, cancellationToken);
        if (pipeline is null)
        {
            return;
        }

        if (archiveExists && pipeline.ArchiveStatus != DispatchStatus.Completed)
        {
            foreach (var waiting in pipeline.ReconcileArchiveCompleted().Where(id => id != beerEntryId))
            {
                await background.PublishAsync(new RefreshResults(competitionId, waiting), cancellationToken);
            }
        }

        if (pipeline.RequestRefresh(beerEntryId))
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return;
        }

        var sheet = await dbContext.GeneratedScoreSheets.FirstOrDefaultAsync(s => s.BeerEntryId == beerEntryId, cancellationToken);
        if (sheet is not null)
        {
            await RegenerateSheetAsync(competition.Name, competitionId, beerEntryId, sheet, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        // Asked again under the lock: it may have been removed meanwhile with the sheets that named an erased judge, and then
        // the rebuild makes it, once they are all there (FR-359).
        if (archiveExists && await dbContext.ResultsArchives.AnyAsync(a => a.CompetitionId == competitionId, cancellationToken))
        {
            await archiveBuilder.BuildAsync(competitionId, cancellationToken);
        }
    }

    private async Task RegenerateSheetAsync(
        string competitionName, Guid competitionId, Guid beerEntryId, GeneratedScoreSheet sheet, CancellationToken cancellationToken)
    {
        var entry = (await resultRecipients.GetEntriesAsync(competitionId, cancellationToken))
            .FirstOrDefault(e => e.EntryId == beerEntryId);
        if (entry is null)
        {
            return;
        }

        var style = (await styleCatalog.GetByCodesAsync([entry.StyleCode], cancellationToken))[entry.StyleCode];
        var evaluations = (await storedEvaluations.GetByEntriesAsync([beerEntryId], cancellationToken))[beerEntryId];

        sheet.PdfBytes = ScoreSheetRenderer.Render(competitionName, entry, style, evaluations);
        sheet.GeneratedAt = DateTimeOffset.UtcNow;
    }
}
