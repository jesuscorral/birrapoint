using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Catalog.Styles.Get;

internal static class Endpoint
{
    internal static void Map(RouteGroupBuilder group) =>
        group.MapGet("/{code}", async (string code, ISender sender, CancellationToken cancellationToken) =>
        {
            var result = await sender.Send(new Request(code), cancellationToken);
            return result is null ? Results.NotFound() : Results.Ok(result);
        })
            .WithName("GetStyleDetail")
            .Produces<Response>()
            .Produces(StatusCodes.Status404NotFound);
}
