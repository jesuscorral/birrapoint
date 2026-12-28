using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.EntryPayments.Get;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapGet("", async (Guid id, ISender sender, CancellationToken cancellationToken) =>
            await sender.Send(new Request(id), cancellationToken) is { } payment ? Results.Ok(payment) : Results.NotFound())
        .WithName("GetEntryPayment")
        .Produces<Response>()
        .Produces(StatusCodes.Status404NotFound);
    }
}
