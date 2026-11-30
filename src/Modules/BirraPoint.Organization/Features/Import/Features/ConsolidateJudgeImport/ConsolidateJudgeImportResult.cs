using BirraPoint.Organization.Features.Judges.CommonComponents.Dtos;

namespace BirraPoint.Organization.Features.Import.Features.ConsolidateJudgeImport;

internal sealed record ConsolidateJudgeImportResult(
    IReadOnlyList<ConsolidatedJudgeDto> Created,
    IReadOnlyList<ConsolidatedJudgeDto> Updated,
    int Excluded,
    IReadOnlyList<JudgeSkipDto> Skipped);
