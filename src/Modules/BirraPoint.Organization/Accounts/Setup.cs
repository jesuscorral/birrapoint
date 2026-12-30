using BirraPoint.Common.Security;
using Microsoft.AspNetCore.Authorization;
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

        // Only who judges or enters beers has data to erase here (FR-346).
        var erasure = endpoints.MapGroup("/api/v1/me/erasure")
            .RequireAuthorization(new AuthorizeAttribute { Roles = $"{Policies.Judge},{Policies.Brewer}" })
            .WithTags("Accounts");
        PreviewErasure.Endpoint.Map(erasure);
        EraseData.Endpoint.Map(erasure);
    }
}
