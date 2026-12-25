using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Entries.GetForm;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapGet("/entry-form", async (string slug, ISender sender, CancellationToken cancellationToken) =>
        {
            var result = await sender.Send(new Request(slug), cancellationToken);
            return result is null ? Results.NotFound() : Results.Ok(result);
        })
        .WithName("GetEntryForm")
        .Produces<Response>()
        .Produces(StatusCodes.Status404NotFound);
    }
}
