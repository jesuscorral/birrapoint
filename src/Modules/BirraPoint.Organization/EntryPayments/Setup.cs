using BirraPoint.Common.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.EntryPayments;

/// <summary>Maps the endpoints of the brewer's own payments (contracts/rest-api.md §Brewer payments): BREWER-only.</summary>
internal static class Setup
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/me/payments/{id:guid}")
            .RequireAuthorization(Policies.Brewer)
            .WithTags("Brewer payments");

        Get.Endpoint.Map(group);
        Continue.Endpoint.Map(group);
        Cancel.Endpoint.Map(group);
    }
}
