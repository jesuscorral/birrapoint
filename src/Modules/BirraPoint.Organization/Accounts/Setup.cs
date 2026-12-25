using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Accounts;

/// <summary>Maps the endpoints of the caller's own account (contracts/rest-api.md §Accounts): any authenticated user,
/// because a new account holds no role yet (FR-195, ADR-0049).</summary>
internal static class Setup
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/me")
            .RequireAuthorization()
            .WithTags("Accounts");

        GrantRole.Endpoint.Map(group);
    }
}
