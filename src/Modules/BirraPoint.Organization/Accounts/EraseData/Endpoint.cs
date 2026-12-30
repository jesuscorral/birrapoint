using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Accounts.EraseData;

internal static class Endpoint
{
    internal sealed record Body(string? Confirmation);

    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapPost("/", async (Body request, ISender sender, CancellationToken cancellationToken) =>
        {
            await sender.Send(new Request(request.Confirmation), cancellationToken);
            return Results.NoContent();
        })
        .WithName("EraseOwnData")
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status409Conflict)
        .Produces(StatusCodes.Status503ServiceUnavailable);
    }
}
