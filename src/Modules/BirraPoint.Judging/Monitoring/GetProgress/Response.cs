using BirraPoint.Judging.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Monitoring.GetProgress;

/// <summary>Per-table snapshot. Completed/expected/percent use the exact same formula as
/// SubmitEvaluation.ComputeTableProgressAsync so this fetched row and a live-updated one via
/// EvaluationCompleted never disagree.</summary>
internal sealed record Response(Guid TableId, string Name, string State, int Completed, int Expected, int Percent);
