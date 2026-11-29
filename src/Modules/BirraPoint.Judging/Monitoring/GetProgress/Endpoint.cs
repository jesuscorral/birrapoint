using BirraPoint.Judging.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Judging.Monitoring.GetProgress;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapGet("/progress", async (Guid competitionId, ISender sender, CancellationToken cancellationToken) =>
        {
            var result = await sender.Send(new Request(competitionId), cancellationToken);
            return result is null ? Results.NotFound() : Results.Ok(result);
        })
        .WithName("GetProgress")
        .Produces<IReadOnlyList<Response>>()
        .Produces(StatusCodes.Status404NotFound);
    }
}
