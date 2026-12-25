using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.JudgeApplications.Decide;

internal static class Endpoint
{
    internal sealed record Body(string? Decision);

    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapPost("/{applicationId:guid}/decision", async (Guid competitionId, Guid applicationId, Body body, ISender sender, CancellationToken cancellationToken) =>
            await sender.Send(new Request(competitionId, applicationId, body.Decision), cancellationToken)
                ? Results.NoContent()
                : Results.NotFound())
        .WithName("DecideJudgeApplication")
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);
    }
}
