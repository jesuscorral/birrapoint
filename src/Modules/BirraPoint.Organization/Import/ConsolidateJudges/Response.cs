using BirraPoint.Organization.Judges.Shared.Dtos;

namespace BirraPoint.Organization.Import.ConsolidateJudges;

internal sealed record ConsolidatedJudgeDto(Guid Id, string Email);

internal sealed record Response(
    IReadOnlyList<ConsolidatedJudgeDto> Created,
    IReadOnlyList<ConsolidatedJudgeDto> Updated,
    int Excluded,
    IReadOnlyList<JudgeSkipDto> Skipped);
