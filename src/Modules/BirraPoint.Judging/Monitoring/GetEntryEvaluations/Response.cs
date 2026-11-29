using BirraPoint.Contracts.Judging.Dtos;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Evaluations.Shared.Dtos;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Monitoring.GetEntryEvaluations;

/// <summary>Reuses EvaluationScoresDto/EvaluationCommentsDto from Evaluations/Shared — same wire
/// shape, no need to redefine. Descriptors/Feedback (Session 2026-09-21) are the organizer's
/// read-only view of the same structured tasting-sheet data the judge filled in.</summary>
internal sealed record EvaluationAuditItemDto(
    string JudgeDisplayName, EvaluationScoresDto Scores, EvaluationCommentsDto Comments, int Total, string Status,
    EvaluationDescriptorsDto? Descriptors, string? Feedback);

internal sealed record Response(string BlindCode, IReadOnlyList<EvaluationAuditItemDto> Evaluations, decimal? ConsolidatedMean);
