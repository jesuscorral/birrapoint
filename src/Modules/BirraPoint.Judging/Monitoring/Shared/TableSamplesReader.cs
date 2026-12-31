using BirraPoint.Contracts.Catalog;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Monitoring.Shared;

/// <summary>A beer as the progress screens name it: blind code and style, never the beer's name or its brewer (FR-389).</summary>
internal sealed record TableSampleInfo(
    Guid TableId, Guid BeerEntryId, string BlindCode, string StyleCode, string StyleName, int? SequenceOrder);

/// <summary>The beers of some tables, in tasting order; by blind code while the order is not fixed.</summary>
internal sealed class TableSamplesReader(JudgingDbContext dbContext, IEntryDirectory entryDirectory, IStyleCatalog styleCatalog)
{
    public async Task<ILookup<Guid, TableSampleInfo>> ReadAsync(IReadOnlyCollection<Guid> tableIds, CancellationToken cancellationToken)
    {
        var rows = await dbContext.TableSamples
            .AsNoTracking()
            .Where(ts => tableIds.Contains(ts.TastingTableId))
            .Select(ts => new { ts.TastingTableId, ts.BeerEntryId, ts.SequenceOrder })
            .ToListAsync(cancellationToken);

        var entries = await entryDirectory.GetSamplesAsync([.. rows.Select(r => r.BeerEntryId)], cancellationToken);
        var styles = await styleCatalog.GetByCodesAsync(
            [.. entries.Values.Select(e => e.StyleCode).Distinct(StringComparer.Ordinal)], cancellationToken);

        return rows
            .Where(r => entries.ContainsKey(r.BeerEntryId))
            .Select(r =>
            {
                var entry = entries[r.BeerEntryId];
                return new TableSampleInfo(
                    r.TastingTableId, r.BeerEntryId, entry.BlindCode, entry.StyleCode,
                    styles.GetValueOrDefault(entry.StyleCode)?.Name ?? entry.StyleCode, r.SequenceOrder);
            })
            .OrderBy(s => s.SequenceOrder ?? int.MaxValue)
            .ThenBy(s => s.BlindCode, StringComparer.Ordinal)
            .ToLookup(s => s.TableId);
    }
}
