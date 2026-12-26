using BirraPoint.Organization.JudgeApplications.Shared;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.JudgeApplications.SetAllergies;

internal static class Endpoint
{
    internal sealed record Body(AllergiesBody? Allergies);

    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapPut("/{id:guid}/allergies", async (Guid id, Body body, ISender sender, CancellationToken cancellationToken) =>
            await sender.Send(new Request(id, body.Allergies), cancellationToken) ? Results.NoContent() : Results.NotFound())
        .WithName("SetJudgeApplicationAllergies")
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);
    }
}
