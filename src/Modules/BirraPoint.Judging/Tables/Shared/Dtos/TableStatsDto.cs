namespace BirraPoint.Judging.Tables.Shared.Dtos;

internal sealed record TableStatsDto(decimal? MeanAbv, int StyleCount, IReadOnlyList<string> Styles);
