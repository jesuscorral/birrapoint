using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Entries.ListRegistrations;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapGet("/", async (Guid competitionId, ISender sender, CancellationToken cancellationToken) =>
            await sender.Send(new Request(competitionId), cancellationToken) is { } registrations
                ? Results.Ok(registrations)
                : Results.NotFound())
        .WithName("ListRegistrations")
        .Produces<IReadOnlyList<Response>>()
        .Produces(StatusCodes.Status404NotFound);
    }
}
