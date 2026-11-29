using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Catalog.Styles;

internal static class Setup
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/styles")
            .WithTags("Catalog");

        List.Endpoint.Map(group);
        Get.Endpoint.Map(group);
    }
}
