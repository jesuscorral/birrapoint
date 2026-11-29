using BirraPoint.Contracts.Catalog;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Persistence;
using BirraPoint.Judging.TastingOrder.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.TastingOrder.Shared;

/// <summary>
/// Shared JudgeSampleDto projection for GetTableSamples and FixOrder's response (data-model.md
/// §Anonymity boundary) — mirrors Tables/Shared/TableProjector's dictionary-lookup shape;
/// entries come from <see cref="IEntryDirectory"/>, whose <see cref="EntrySampleInfo"/> physically lacks
/// BeerName and every Participant/EntryCollaborator field (BR-01/FR-019).
/// </summary>
internal sealed class JudgeSampleProjector(JudgingDbContext dbContext, IStyleCatalog styleCatalog, IEntryDirectory entryDirectory)
{
    public async Task<IReadOnlyList<JudgeSampleDto>> ProjectAsync(Guid tableId, Guid judgeId, CancellationToken cancellationToken)
    {
        var evaluationStatusByEntryId = await dbContext.Evaluations
            .AsNoTracking()
            .Where(e => e.TastingTableId == tableId && e.JudgeId == judgeId)
            .ToDictionaryAsync(e => e.BeerEntryId, e => e.Status, cancellationToken);

        var samples = await dbContext.TableSamples
            .AsNoTracking()
            .Where(ts => ts.TastingTableId == tableId)
            .ToListAsync(cancellationToken);

        var entryIds = samples.Select(s => s.BeerEntryId).ToList();
        var entries = (await entryDirectory.GetSamplesAsync(entryIds, cancellationToken)).Values.ToList();

        var styleCodes = entries.Select(e => e.StyleCode).Distinct(StringComparer.Ordinal).ToList();
        var styleByCode = await styleCatalog.GetByCodesAsync(styleCodes, cancellationToken);

        var sequenceByEntryId = samples.ToDictionary(s => s.BeerEntryId, s => s.SequenceOrder);

        return entries
            .Select(e => new JudgeSampleDto(
                e.Id,
                e.BlindCode,
                e.StyleCode,
                styleByCode.TryGetValue(e.StyleCode, out var style) ? style.Name : e.StyleCode,
                e.AbvPercent,
                sequenceByEntryId[e.Id],
                MapEvaluationStatus(evaluationStatusByEntryId, e.Id),
                e.EntryInstructions))
            .OrderBy(dto => dto.SequenceOrder ?? int.MaxValue)
            .ThenBy(dto => dto.BlindCode, StringComparer.Ordinal)
            .ToList();
    }

    private static string MapEvaluationStatus(Dictionary<Guid, EvaluationStatus> statuses, Guid beerEntryId)
    {
        if (!statuses.TryGetValue(beerEntryId, out var status))
        {
            return "NotStarted";
        }

        return status == EvaluationStatus.PendingConsensus ? "PendingConsensus" : "Submitted";
    }
}
