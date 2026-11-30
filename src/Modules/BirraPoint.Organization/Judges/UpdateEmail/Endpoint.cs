using BirraPoint.Organization.Judges.Shared.Dtos;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Judges.UpdateEmail;

internal static class Endpoint
{
    internal sealed record Body(string Email);

    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapPut("/{judgeId:guid}", async (
            Guid competitionId, Guid judgeId, Body request, ISender sender, CancellationToken cancellationToken) =>
        {
            var result = await sender.Send(new Request(competitionId, judgeId, request.Email), cancellationToken);
            return result is null ? Results.NotFound() : Results.Ok(result);
        })
        .WithName("UpdateJudgeEmail")
        .Produces<JudgeProfileDto>()
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);
    }
}
