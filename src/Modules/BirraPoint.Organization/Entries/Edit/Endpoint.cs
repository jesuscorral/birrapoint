using BirraPoint.Organization.Entries.Shared;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Entries.Edit;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapPut("/{id:guid}", async (Guid id, Request command, ISender sender, CancellationToken cancellationToken) =>
            await sender.Send(command with { EntryId = id }, cancellationToken) is { } response
                ? Results.Ok(response)
                : Results.NotFound())
        .WithName("EditMyEntry")
        .Produces<EntryResponse>()
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);
    }
}
