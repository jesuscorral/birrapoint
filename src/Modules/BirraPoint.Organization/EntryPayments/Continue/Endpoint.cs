using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.EntryPayments.Continue;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapPost("/checkout", async (Guid id, ISender sender, CancellationToken cancellationToken) =>
            await sender.Send(new Request(id), cancellationToken) is { } page ? Results.Ok(page) : Results.NotFound())
        .WithName("ContinueEntryPayment")
        .Produces<Response>()
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);
    }
}
