using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Entries.GetMine;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapGet("/{id:guid}", async (Guid id, ISender sender, CancellationToken cancellationToken) =>
            await sender.Send(new Request(id), cancellationToken) is { } response ? Results.Ok(response) : Results.NotFound())
        .WithName("GetMyEntry")
        .Produces<Response>()
        .Produces(StatusCodes.Status404NotFound);
    }
}
