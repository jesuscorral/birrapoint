using BirraPoint.Common.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Competitions;

/// <summary>Maps every Competitions endpoint (contracts/rest-api.md §Competitions): ORGANIZER-only.</summary>
internal static class Setup
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/competitions")
            .RequireAuthorization(Policies.Organizer)
            .WithTags("Competitions");

        Create.Endpoint.Map(group);
        List.Endpoint.Map(group);
        Get.Endpoint.Map(group);
        Update.Endpoint.Map(group);
        ChangeState.Endpoint.Map(group);
        GetCategories.Endpoint.Map(group);
        SetCategories.Endpoint.Map(group);
        ListEntries.Endpoint.Map(group);
    }
}
