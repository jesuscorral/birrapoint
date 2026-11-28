using BirraPoint.Catalog.Features.Catalog.Features.GetStyleDetails;
using BirraPoint.Catalog.Features.Catalog.Features.GetStyles;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
namespace BirraPoint.Catalog.Features.Catalog;

internal sealed record StyleSummaryDto(string Code, string Name, string CategoryNumber, string CategoryName);


internal static class CatalogEndpoints
{
    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/styles")
            .WithTags("Catalog");

        group.MapGetStylesEndpoint()
            .MapGetStyleDetailsEndpoint();

        return endpoints;
    }
}
