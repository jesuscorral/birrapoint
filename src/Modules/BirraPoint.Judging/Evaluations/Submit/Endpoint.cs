using BirraPoint.Common.Realtime;
using BirraPoint.Contracts.Judging.Dtos;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Errors;
using BirraPoint.Judging.Evaluations.Shared.Dtos;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Npgsql;

namespace BirraPoint.Judging.Evaluations.Submit;

/// <summary>Descriptors/Feedback (Session 2026-09-21) are optional — a request body that omits them
/// entirely still binds fine (both default to null).</summary>
internal sealed record Body(
    Guid BeerEntryId, EvaluationScoresDto Scores, EvaluationCommentsDto Comments,
    EvaluationDescriptorsDto? Descriptors = null, string? Feedback = null);

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapPost("/", async (
            Guid tableId,
            [FromHeader(Name = "X-Idempotency-Key")] string? idempotencyKey,
            Body request,
            ISender sender,
            CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(idempotencyKey))
            {
                return Results.BadRequest();
            }

            var command = new Request(
                tableId, request.BeerEntryId, request.Scores, request.Comments, request.Descriptors, request.Feedback);
            var result = await sender.Send(command, cancellationToken);

            return result switch
            {
                null => Results.NotFound(),
                { IsNewSubmission: true } => Results.Created(
                    $"/api/v1/me/tables/{tableId}/evaluations/{result.EvaluationId}", result),
                _ => Results.Ok(result),
            };
        })
        .WithName("SubmitEvaluation")
        .Produces<Response>(StatusCodes.Status201Created)
        .Produces<Response>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);
    }
}
