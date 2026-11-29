using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Persistence;
using BirraPoint.Judging.Tables.Shared.Dtos;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Judging.Tables.List;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapGet("/", async (Guid competitionId, ISender sender, CancellationToken cancellationToken) =>
        {
            var result = await sender.Send(new Request(competitionId), cancellationToken);
            return result is null ? Results.NotFound() : Results.Ok(result);
        })
        .WithName("ListTables")
        .Produces<IReadOnlyList<TableDto>>()
        .Produces(StatusCodes.Status404NotFound);
    }
}
