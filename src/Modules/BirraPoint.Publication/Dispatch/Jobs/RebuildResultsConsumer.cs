using BirraPoint.Common.Messaging;
using BirraPoint.Common.Persistence;
using BirraPoint.Contracts.Catalog;
using BirraPoint.Contracts.Judging;
using BirraPoint.Contracts.Organization;
using BirraPoint.Publication.Dispatch.Shared;
using BirraPoint.Publication.Domain;
using BirraPoint.Publication.Persistence;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace BirraPoint.Publication.Dispatch.Jobs;

/// <summary>
/// Makes again the sheets and the archive that were removed because they named an erased judge (FR-359). It works on
/// whatever is missing, under the pipeline row lock like every other step, so repeating it is harmless; nobody is emailed.
/// It never gives up: after the last attempt of the bus it is published again for later.
/// </summary>
internal sealed class RebuildResultsConsumer(
    PublicationDbContext dbContext,
    ICompetitionAccess competitionAccess,
    IResultRecipients resultRecipients,
    IStyleCatalog styleCatalog,
    IStoredEvaluations storedEvaluations,
    ResultsArchiveBuilder archiveBuilder,
    IIsolatedWriter isolatedWriter,
    IOptions<MessagingOptions> messagingOptions) : IConsumer<RebuildResults>
{
    private static readonly TimeSpan NextRound = TimeSpan.FromMinutes(5);

    public async Task Consume(ConsumeContext<RebuildResults> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            await RebuildAsync(context.Message.CompetitionId, context.CancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException
            && BackgroundAttempt.From(context, messagingOptions.Value).IsFinal)
        {
            await isolatedWriter.RunAsync(
                async (services, ct) =>
                {
                    await services.GetRequiredService<IOutboxPublisher>().PublishAsync(context.Message, NextRound, ct);
                    await services.GetRequiredService<PublicationDbContext>().SaveChangesAsync(ct);
                },
                CancellationToken.None);
            throw;
        }
    }

    private async Task RebuildAsync(Guid competitionId, CancellationToken cancellationToken)
    {
        var competition = await competitionAccess.GetAsync(competitionId, cancellationToken);
        if (competition is not { State: CompetitionState.Finalized })
        {
            return;
        }

        var pipeline = await dbContext.LockPipelineAsync(competitionId, cancellationToken);
        if (pipeline is { SheetsStatus: not DispatchStatus.Completed })
        {
            return;
        }

        var entries = await resultRecipients.GetEntriesAsync(competitionId, cancellationToken);
        var entryIds = entries.Select(e => e.EntryId).ToList();
        var present = await dbContext.GeneratedScoreSheets
            .Where(s => entryIds.Contains(s.BeerEntryId))
            .Select(s => s.BeerEntryId)
            .ToListAsync(cancellationToken);
        var missing = entries.Where(e => !present.Contains(e.EntryId)).ToList();
        var styles = await styleCatalog.GetByCodesAsync(
            [.. missing.Select(e => e.StyleCode).Distinct(StringComparer.Ordinal)], cancellationToken);
        var evaluations = await storedEvaluations.GetByEntriesAsync([.. missing.Select(e => e.EntryId)], cancellationToken);
        foreach (var entry in missing)
        {
            dbContext.GeneratedScoreSheets.Add(new GeneratedScoreSheet
            {
                BeerEntryId = entry.EntryId,
                PdfBytes = ScoreSheetRenderer.Render(competition.Name, entry, styles[entry.StyleCode], evaluations[entry.EntryId]),
                GeneratedAt = DateTimeOffset.UtcNow,
            });
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        // Results older than the pipeline have no row, and an archive that failed before is not made here.
        if (pipeline is null or { ArchiveStatus: DispatchStatus.Completed })
        {
            await archiveBuilder.BuildAsync(competitionId, cancellationToken);
        }
    }
}
