using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Catalog.Styles.List;

internal static class Endpoint
{
    internal static void Map(RouteGroupBuilder group) =>
        group.MapGet("", async (ISender sender, CancellationToken cancellationToken) =>
            Results.Ok(await sender.Send(new Request(), cancellationToken)))
            .WithName("GetStyles")
            .Produces<IReadOnlyList<Response>>();
}
