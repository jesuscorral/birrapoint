using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Evaluations.Shared;
using BirraPoint.Judging.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Monitoring.Shared;

internal sealed record TableProgress(int Completed, int Expected, int Percent, IReadOnlyList<SampleProgressDto> Samples);

/// <summary>The progress of some tables and of each of their beers. A fixed number of queries whatever the number of tables:
/// organizers keep this open, and it is read again on every change, during the event.</summary>
internal sealed class TableProgressReader(JudgingDbContext dbContext, TableSamplesReader samplesReader)
{
    public async Task<IReadOnlyDictionary<Guid, TableProgress>> ReadAsync(
        IReadOnlyCollection<Guid> tableIds, CancellationToken cancellationToken)
    {
        var judgeCounts = await dbContext.TableJudges
            .AsNoTracking()
            .Where(tj => tableIds.Contains(tj.TastingTableId) && tj.RemovedAt == null)
            .GroupBy(tj => tj.TastingTableId)
            .Select(g => new { TableId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.TableId, x => x.Count, cancellationToken);

        // An entry sits at one table at most, so its id is enough as the key.
        var completedByEntry = await dbContext.EvaluationsOfActiveJudges()
            .Where(e => tableIds.Contains(e.TastingTableId))
            .GroupBy(e => e.BeerEntryId)
            .Select(g => new { EntryId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.EntryId, x => x.Count, cancellationToken);

        var disputedEntries = await dbContext.DiscrepancyAlerts
            .AsNoTracking()
            .Where(a => tableIds.Contains(a.TastingTableId) && a.Status == DiscrepancyStatus.Open)
            .Select(a => a.BeerEntryId)
            .ToHashSetAsync(cancellationToken);

        var samplesByTable = await samplesReader.ReadAsync(tableIds, cancellationToken);

        return tableIds.ToDictionary(id => id, id =>
        {
            var judges = judgeCounts.GetValueOrDefault(id);
            var samples = samplesByTable[id]
                .Select(s => new SampleProgressDto(
                    s.BeerEntryId, s.BlindCode, s.StyleCode, s.StyleName, s.SequenceOrder,
                    completedByEntry.GetValueOrDefault(s.BeerEntryId), judges, disputedEntries.Contains(s.BeerEntryId)))
                .ToList();
            var completed = samples.Sum(s => s.Completed);
            var expected = judges * samples.Count;
            return new TableProgress(completed, expected, TableProgressCount.Percent(completed, expected), samples);
        });
    }
}
