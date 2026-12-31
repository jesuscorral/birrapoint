using BirraPoint.Judging.Monitoring.Shared;

namespace BirraPoint.Judging.Monitoring.GetProgress;

/// <summary>Per-table snapshot with its beers (FR-382). Completed/expected/percent follow the same rule as the live
/// EvaluationCompleted event (TableProgressCount), so a fetched row and a live-updated one never disagree.</summary>
internal sealed record Response(
    Guid TableId, string Name, string State, int Completed, int Expected, int Percent, IReadOnlyList<SampleProgressDto> Samples);
