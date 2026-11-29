using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Publication.Dispatch.GetStatus;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder group) =>
        group.MapGet("/dispatch", async (Guid competitionId, ISender sender, CancellationToken cancellationToken) =>
        {
            var result = await sender.Send(new Request(competitionId), cancellationToken);
            return result is null ? Results.NotFound() : Results.Ok(result);
        })
        .WithName("GetDispatchStatus")
        .Produces<IReadOnlyList<Response>>()
        .Produces(StatusCodes.Status404NotFound);
}
