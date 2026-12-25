using BirraPoint.Common.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Entries;

/// <summary>Maps the brewer registration endpoints (contracts/rest-api.md §Brewer registration): BREWER-only.</summary>
internal static class Setup
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/competitions/by-slug/{slug}")
            .RequireAuthorization(Policies.Brewer)
            .WithTags("Brewer registration");

        GetForm.Endpoint.Map(group);
        Register.Endpoint.Map(group);
    }
}
