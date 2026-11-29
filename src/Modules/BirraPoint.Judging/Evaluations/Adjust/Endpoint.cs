using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Errors;
using BirraPoint.Judging.Evaluations.Shared.Dtos;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Judging.Evaluations.Adjust;

internal sealed record Body(EvaluationScoresDto Scores, EvaluationCommentsDto Comments);

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapPut("/{evaluationId:guid}", async (
            Guid tableId, Guid evaluationId, Body request, ISender sender, CancellationToken cancellationToken) =>
        {
            var command = new Request(tableId, evaluationId, request.Scores, request.Comments);
            var result = await sender.Send(command, cancellationToken);
            return result is null ? Results.NotFound() : Results.Ok(result);
        })
        .WithName("AdjustEvaluation")
        .Produces<Response>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);
    }
}
