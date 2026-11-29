using System.Text.Json.Serialization;
using BirraPoint.Contracts.Judging.Dtos;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Errors;
using BirraPoint.Judging.Evaluations.Shared.Dtos;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BirraPoint.Judging.Evaluations.Submit;

/// <summary>contracts/rest-api.md §Judge workspace success shape: `{ evaluationId, status, total,
/// discrepancy? }`. <see cref="Status"/> is "Confirmed" or "PendingConsensus" depending on whether
/// this submission's total lands within 7 points of every other submitted total for the same
/// sample (FR-031). <see cref="IsNewSubmission"/> is not part of the wire contract; the endpoint
/// reads it to choose 201 (fresh insert) vs 200 (idempotent replay, FR-029/R-07) and then it's
/// excluded from the body.</summary>
internal sealed record Response(Guid EvaluationId, string Status, int Total, DiscrepancyView? Discrepancy)
{
    [JsonIgnore]
    public bool IsNewSubmission { get; init; }
}
