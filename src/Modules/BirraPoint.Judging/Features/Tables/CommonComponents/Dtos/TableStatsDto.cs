namespace BirraPoint.Judging.Features.Tables.CommonComponents.Dtos;

internal sealed record TableStatsDto(decimal? MeanAbv, int StyleCount, IReadOnlyList<string> Styles);
