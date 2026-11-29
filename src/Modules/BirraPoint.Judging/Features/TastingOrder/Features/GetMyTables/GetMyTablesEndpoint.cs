using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Judging.Features.TastingOrder.Features.GetMyTables;

internal static class GetMyTablesEndpoint
{
    internal static IEndpointRouteBuilder MapGetMyTablesEndpoint(this IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapGet("/", async (ISender sender, CancellationToken cancellationToken) =>
            Results.Ok(await sender.Send(new GetMyTablesQuery(), cancellationToken)))
        .WithName("GetMyTables")
        .Produces<IReadOnlyList<JudgeTableSummaryDto>>();

        return endpointsGroup;
    }
}
