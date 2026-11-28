using BirraPoint.Catalog.Features.Catalog;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
namespace BirraPoint.Catalog;

public static class CatalogModuleEndpoints
{
    public static IEndpointRouteBuilder MapCatalogModule(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapCatalogEndpoints();

        return endpoints;
    }
}
