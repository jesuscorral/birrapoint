using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Persistence;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Judging.TastingOrder.GetMyTables;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapGet("/", async (ISender sender, CancellationToken cancellationToken) =>
            Results.Ok(await sender.Send(new Request(), cancellationToken)))
        .WithName("GetMyTables")
        .Produces<IReadOnlyList<Response>>();
    }
}
