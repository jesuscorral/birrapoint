using BirraPoint.Publication.Features.Dispatch;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
namespace BirraPoint.Publication;

public static class PublicationModuleEndpoints
{
    public static IEndpointRouteBuilder MapPublicationModule(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapDispatchEndpoints();

        return endpoints;
    }
}
