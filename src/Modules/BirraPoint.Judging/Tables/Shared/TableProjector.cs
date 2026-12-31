using BirraPoint.Contracts.Catalog;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Evaluations.Shared;
using BirraPoint.Judging.Persistence;
using BirraPoint.Judging.Tables.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Tables.Shared;

/// <summary>Builds the GET/response projection for persisted tables — shared by ListTables and the CreateTable/UpdateTable responses.</summary>
internal sealed class TableProjector(
    JudgingDbContext dbContext, IStyleCatalog styleCatalog, IJudgeDirectory judgeDirectory, IEntryDirectory entryDirectory)
{
    /// <summary>Single-table projection, for the CreateTable/UpdateTable responses.</summary>
    public async Task<TableDto> ProjectAsync(Guid tableId, CancellationToken cancellationToken)
    {
        var projected = await ProjectManyAsync([tableId], cancellationToken);
        return projected.Single();
    }

    public async Task<IReadOnlyList<TableDto>> ProjectManyAsync(IReadOnlyList<Guid> tableIds, CancellationToken cancellationToken)
    {
        if (tableIds.Count == 0)
        {
            return [];
        }

        var tables = await dbContext.TastingTables
            .AsNoTracking()
            .Where(t => tableIds.Contains(t.Id))
            .Include(t => t.Judges.Where(j => j.RemovedAt == null))
            .Include(t => t.Samples)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        var judgeIds = tables.SelectMany(t => t.Judges).Select(j => j.JudgeId).Distinct().ToList();
        var judgeById = (await judgeDirectory.GetSummariesAsync(judgeIds, cancellationToken))
            .ToDictionary(j => j.Id, j => new TableJudgeDto(j.Id, j.Email, j.DisplayName));

        var entryIds = tables.SelectMany(t => t.Samples).Select(s => s.BeerEntryId).Distinct().ToList();
        var entryById = await entryDirectory.GetSamplesAsync(entryIds, cancellationToken);
        var entries = entryById.Values.ToList();

        var styleCodes = entries.Select(e => e.StyleCode).Distinct(StringComparer.Ordinal).ToList();
        var styleByCode = await styleCatalog.GetByCodesAsync(styleCodes, cancellationToken);

        var submittedByTableId = (await dbContext.EvaluationsOfActiveJudges()
                .Where(e => tableIds.Contains(e.TastingTableId))
                .GroupBy(e => e.TastingTableId)
                .Select(g => new { TableId = g.Key, Count = g.Count() })
                .ToListAsync(cancellationToken))
            .ToDictionary(g => g.TableId, g => g.Count);

        var tableById = tables.ToDictionary(t => t.Id);

        return tableIds
            .Where(tableById.ContainsKey)
            .Select(id =>
            {
                var table = tableById[id];

                var judges = table.Judges
                    .Select(j => judgeById.TryGetValue(j.JudgeId, out var dto) ? dto : null)
                    .Where(dto => dto is not null)
                    .Select(dto => dto!)
                    .ToList();

                var samples = table.Samples
                    .Select(s => entryById.TryGetValue(s.BeerEntryId, out var e) ? e : null)
                    .Where(e => e is not null)
                    .Select(e =>
                    {
                        styleByCode.TryGetValue(e!.StyleCode, out var style);
                        return new TableSampleDto(
                            e.Id, e.BlindCode, e.StyleCode, style?.Name ?? e.StyleCode, style?.AbvLow, style?.AbvHigh,
                            e.AbvPercent, e.NotValidForBos, e.EntryInstructions,
                            e.CompetitionCategoryName, style?.CategoryNumber, style?.CategoryName);
                    })
                    .ToList();

                var meanAbv = samples.Count > 0
                    ? Math.Round(samples.Average(s => s.AbvPercent), 2)
                    : (decimal?)null;

                var styleNames = samples.Select(s => s.StyleName).Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.CurrentCulture).ToList();
                var stats = new TableStatsDto(meanAbv, styleNames.Count, styleNames);

                submittedByTableId.TryGetValue(id, out var submitted);
                var progress = new TableProgressDto(submitted, judges.Count * samples.Count);

                return new TableDto(table.Id, table.Name, table.State, judges, samples, progress, stats);
            })
            .ToList();
    }
}
