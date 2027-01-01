using BirraPoint.Common.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Judging.Monitoring;

/// <summary>Maps the organizer's reads of the judging (contracts/rest-api.md §Monitoring &amp; audit) — ORGANIZER-only.</summary>
internal static class Setup
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/competitions/{competitionId:guid}")
            .RequireAuthorization(Policies.Organizer)
            .WithTags("Monitoring");

        GetProgress.Endpoint.Map(group);
        GetEntryEvaluations.Endpoint.Map(group);
        GetTableProgress.Endpoint.Map(group);
        GetJudgeEvaluations.Endpoint.Map(group);
    }
}
