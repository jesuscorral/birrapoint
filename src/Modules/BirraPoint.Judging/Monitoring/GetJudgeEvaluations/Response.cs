using BirraPoint.Contracts.Judging.Dtos;
using BirraPoint.Judging.Evaluations.Shared.Dtos;

namespace BirraPoint.Judging.Monitoring.GetJudgeEvaluations;

internal sealed record JudgeDto(Guid JudgeId, string DisplayName, bool Removed);

internal sealed record JudgeEvaluationDto(
    EvaluationScoresDto Scores, EvaluationCommentsDto Comments, int Total, string Status,
    EvaluationDescriptorsDto? Descriptors, string? Feedback, DateTimeOffset SubmittedAt);

/// <summary>A beer of the table; Evaluation is null while the judge has not submitted it.</summary>
internal sealed record JudgeSampleEvaluationDto(
    Guid BeerEntryId, string BlindCode, string StyleCode, string StyleName, int? SequenceOrder, JudgeEvaluationDto? Evaluation);

internal sealed record Response(
    Guid TableId, string TableName, string TableState, JudgeDto Judge, IReadOnlyList<JudgeSampleEvaluationDto> Samples);
