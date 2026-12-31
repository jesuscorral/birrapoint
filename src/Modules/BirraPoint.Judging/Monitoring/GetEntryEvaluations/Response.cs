using BirraPoint.Contracts.Judging.Dtos;
using BirraPoint.Judging.Evaluations.Shared.Dtos;

namespace BirraPoint.Judging.Monitoring.GetEntryEvaluations;

/// <summary>Reuses EvaluationScoresDto/EvaluationCommentsDto from Evaluations/Shared — same wire
/// shape, no need to redefine. Descriptors/Feedback (Session 2026-09-21) are the organizer's
/// read-only view of the same structured tasting-sheet data the judge filled in. Removed: the judge no longer sits at the table (FR-388).</summary>
internal sealed record EvaluationAuditItemDto(
    string JudgeDisplayName, bool Removed, EvaluationScoresDto Scores, EvaluationCommentsDto Comments, int Total, string Status,
    EvaluationDescriptorsDto? Descriptors, string? Feedback);

internal sealed record Response(string BlindCode, IReadOnlyList<EvaluationAuditItemDto> Evaluations, decimal? ConsolidatedMean);
