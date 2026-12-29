using BirraPoint.Common.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Judges;

/// <summary>Maps the Judges endpoints (contracts/rest-api.md §Judges): ORGANIZER-only. Judges come from the JudgeApplications
/// area.</summary>
internal static class Setup
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/competitions/{competitionId:guid}/judges")
            .RequireAuthorization(Policies.Organizer)
            .WithTags("Judges");

        List.Endpoint.Map(group);
    }
}
