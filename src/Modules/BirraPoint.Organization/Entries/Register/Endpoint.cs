using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Entries.Register;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapPost("/entries", async (string slug, Request command, ISender sender, CancellationToken cancellationToken) =>
        {
            var result = await sender.Send(command with { Slug = slug }, cancellationToken);
            if (result is null)
            {
                return Results.NotFound();
            }

            return result.Replayed ? Results.Ok(result) : Results.Created((string?)null, result);
        })
        .WithName("RegisterEntries")
        .Produces<Response>()
        .Produces<Response>(StatusCodes.Status201Created)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);
    }
}
