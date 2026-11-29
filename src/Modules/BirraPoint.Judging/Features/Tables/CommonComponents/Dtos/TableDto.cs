using BirraPoint.Judging.Domain;

namespace BirraPoint.Judging.Features.Tables.CommonComponents.Dtos;

internal sealed record TableDto(
    Guid Id,
    string Name,
    TableState State,
    IReadOnlyList<TableJudgeDto> Judges,
    IReadOnlyList<TableSampleDto> Samples,
    TableProgressDto Progress,
    TableStatsDto Stats);

