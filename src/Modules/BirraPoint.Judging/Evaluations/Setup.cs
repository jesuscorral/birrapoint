using BirraPoint.Common.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Judging.Evaluations;

/// <summary>Maps the evaluation endpoints (contracts/rest-api.md §Judge workspace, §Monitoring &amp; audit).</summary>
internal static class Setup
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/me/tables/{tableId:guid}/evaluations")
            .RequireAuthorization(Policies.Judge)
            .WithTags("Evaluations");

        Submit.Endpoint.Map(group);
        Adjust.Endpoint.Map(group);

        // Different path shape than the /evaluations group above: a sibling resource under the same
        // /me/tables/{tableId} prefix, same JUDGE-only convention.
        var closeGroup = endpoints.MapGroup("/api/v1/me/tables/{tableId:guid}")
            .RequireAuthorization(Policies.Judge)
            .WithTags("Evaluations");

        CloseTable.Endpoint.Map(closeGroup);
        GetCloseReadiness.Endpoint.Map(closeGroup);
        GetMyDiscrepancies.Endpoint.Map(closeGroup);

        var correctionGroup = endpoints.MapGroup("/api/v1/competitions/{id:guid}/evaluations")
            .RequireAuthorization(Policies.Organizer)
            .WithTags("Evaluations");

        Correct.Endpoint.Map(correctionGroup);
    }
}
