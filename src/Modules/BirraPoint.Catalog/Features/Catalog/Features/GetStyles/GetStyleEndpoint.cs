using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Catalog.Features.Catalog.Features.GetStyles;

internal static class GetStyleEndpoint
{
    internal static IEndpointRouteBuilder MapGetStylesEndpoint(this IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapGet("", async (ISender sender, CancellationToken cancellationToken) =>
            Results.Ok(await sender.Send(new GetStylesQuery(), cancellationToken)))
            .WithName("GetStyles")

            .Produces<IReadOnlyList<StyleSummaryDto>>();

        return endpointsGroup;
    }

}
