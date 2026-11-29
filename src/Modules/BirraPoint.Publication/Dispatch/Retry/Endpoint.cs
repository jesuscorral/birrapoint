using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Publication.Dispatch.Retry;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder group) =>
        group.MapPost("/dispatch/retries", async (
            Guid competitionId, Request command, ISender sender, CancellationToken cancellationToken) =>
        {
            var succeeded = await sender.Send(command with { CompetitionId = competitionId }, cancellationToken);
            return succeeded ? Results.Ok() : Results.NotFound();
        })
        .WithName("RetryDispatch")
        .Produces(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status404NotFound);
}
