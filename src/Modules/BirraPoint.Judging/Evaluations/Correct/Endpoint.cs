using BirraPoint.Contracts.Judging.Dtos;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Evaluations.Shared.Dtos;
using BuildingBlocks.Audit;
using BuildingBlocks.Identity;
using BuildingBlocks.Messaging;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Judging.Evaluations.Correct;

internal sealed record Body(
    EvaluationScoresDto Scores, EvaluationCommentsDto Comments,
    EvaluationDescriptorsDto? Descriptors = null, string? Feedback = null);

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapPut("/{evaluationId:guid}", async (
            Guid id, Guid evaluationId, Body request, ISender sender, CancellationToken cancellationToken) =>
        {
            var command = new Request(
                id, evaluationId, request.Scores, request.Comments, request.Descriptors, request.Feedback);
            var result = await sender.Send(command, cancellationToken);
            return result is null ? Results.NotFound() : Results.Ok(result);
        })
        .WithName("CorrectEvaluation")
        .Produces<Response>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status404NotFound);
    }
}
