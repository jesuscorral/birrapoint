using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Errors;
using BirraPoint.Judging.Persistence;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Judging.Evaluations.CloseTable;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapPost("/close", async (Guid tableId, ISender sender, CancellationToken cancellationToken) =>
        {
            // Response.ConsolidatedScores is organizer-only data (contracts/rest-api.md and
            // signalr-hub.md deliberately withhold per-sample means from judges — they only learn
            // the table closed) — the handler's own return value is used internally to build the
            // organizer SignalR event, but the judge's HTTP response must not include it.
            var result = await sender.Send(new Request(tableId), cancellationToken);
            return result is null ? Results.NotFound() : Results.Ok(new { tableId });
        })
        .WithName("CloseTable")
        .Produces<object>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);
    }
}
