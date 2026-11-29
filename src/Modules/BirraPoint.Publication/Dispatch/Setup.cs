using BirraPoint.Common.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Publication.Dispatch;

/// <summary>Maps the Results &amp; dispatch endpoints (contracts/rest-api.md §Results &amp; dispatch) — ORGANIZER-only.</summary>
internal static class Setup
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/competitions/{competitionId:guid}")
            .RequireAuthorization(Policies.Organizer)
            .WithTags("Dispatch");

        GetArchive.Endpoint.Map(group);
        GetStatus.Endpoint.Map(group);
        Retry.Endpoint.Map(group);
    }
}
