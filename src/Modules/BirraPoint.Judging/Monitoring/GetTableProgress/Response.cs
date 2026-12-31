using BirraPoint.Judging.Monitoring.Shared;

namespace BirraPoint.Judging.Monitoring.GetTableProgress;

internal sealed record JudgeProgressDto(Guid JudgeId, string DisplayName, bool Removed, int Completed);

internal sealed record SubmittedEvaluationDto(Guid JudgeId, Guid BeerEntryId, string Status, int Total);

internal sealed record InvolvedJudgeDto(Guid JudgeId, string DisplayName, int Total);

internal sealed record OpenDiscrepancyDto(
    Guid AlertId, Guid BeerEntryId, string BlindCode, IReadOnlyList<InvolvedJudgeDto> Judges);

/// <summary>Evaluations holds only what was submitted: a judge and beer that are not there are pending.</summary>
internal sealed record Response(
    Guid TableId, string Name, string State, bool OrderFixed, int Completed, int Expected, int Percent,
    IReadOnlyList<JudgeProgressDto> Judges, IReadOnlyList<SampleProgressDto> Samples,
    IReadOnlyList<SubmittedEvaluationDto> Evaluations, IReadOnlyList<OpenDiscrepancyDto> Discrepancies);
