using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Evaluations.Shared;

/// <summary>Loads what a table needs to decide whether it can close, for the close command (after its row lock) and for the
/// close readiness alike, so both decide on the same facts (FR-176).</summary>
internal sealed class TableCloseFactsLoader(JudgingDbContext dbContext, IEntryDirectory entryDirectory)
{
    public async Task<TableCloseFacts> LoadAsync(Guid tableId, CancellationToken cancellationToken)
    {
        var activeJudgeIds = await dbContext.TableJudges
            .Where(tj => tj.TastingTableId == tableId && tj.RemovedAt == null)
            .Select(tj => tj.JudgeId)
            .ToListAsync(cancellationToken);

        var sampleBeerEntryIds = await dbContext.TableSamples
            .Where(ts => ts.TastingTableId == tableId)
            .OrderBy(ts => ts.SequenceOrder)
            .Select(ts => ts.BeerEntryId)
            .ToListAsync(cancellationToken);

        var blindCodeByEntryId = (await entryDirectory.GetSamplesAsync(sampleBeerEntryIds, cancellationToken))
            .ToDictionary(kv => kv.Key, kv => kv.Value.BlindCode);

        // Single fetch for both the completeness check and the consolidated means.
        var evaluationRows = await dbContext.Evaluations
            .Where(e => e.TastingTableId == tableId)
            .Select(e => new { e.JudgeId, e.BeerEntryId, e.Total })
            .ToListAsync(cancellationToken);

        var openDiscrepancyEntryIds = await dbContext.DiscrepancyAlerts
            .Where(d => d.TastingTableId == tableId && d.Status == DiscrepancyStatus.Open)
            .Select(d => d.BeerEntryId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var consolidatedScores = evaluationRows
            .GroupBy(e => e.BeerEntryId)
            .Select(g => new ConsolidatedScore(blindCodeByEntryId[g.Key], Evaluation.ConsolidatedMean(g.Select(e => e.Total).ToList())))
            .ToList();

        return new TableCloseFacts(
            activeJudgeIds,
            sampleBeerEntryIds,
            evaluationRows.Select(e => (e.JudgeId, e.BeerEntryId)).ToList(),
            openDiscrepancyEntryIds,
            blindCodeByEntryId,
            consolidatedScores);
    }
}
