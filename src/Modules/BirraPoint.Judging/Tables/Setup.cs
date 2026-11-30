using BirraPoint.Common.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Judging.Tables;

/// <summary>Maps the tasting-table endpoints (contracts/rest-api.md §Tables) — ORGANIZER-only.</summary>
internal static class Setup
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/competitions/{competitionId:guid}/tables")
            .RequireAuthorization(Policies.Organizer)
            .WithTags("Tables");

        Create.Endpoint.Map(group);
        Update.Endpoint.Map(group);
        List.Endpoint.Map(group);
    }
}
