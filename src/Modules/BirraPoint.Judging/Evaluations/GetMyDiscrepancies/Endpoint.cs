using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Evaluations.Shared.Dtos;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Judging.Evaluations.GetMyDiscrepancies;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        // Path matches contracts/rest-api.md §Judge workspace exactly: GET /me/tables/{tableId}/discrepancies
        // (a sibling of /evaluations, not nested under it).
        endpointsGroup.MapGet("/discrepancies", async (Guid tableId, ISender sender, CancellationToken cancellationToken) =>
        {
            var result = await sender.Send(new Request(tableId), cancellationToken);
            return result is null ? Results.NotFound() : Results.Ok(result);
        })
        .WithName("GetMyDiscrepancies")
        .Produces<IReadOnlyList<DiscrepancyView>>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status404NotFound);
    }
}
