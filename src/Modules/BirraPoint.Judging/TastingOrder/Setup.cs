using BirraPoint.Common.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Judging.TastingOrder;

/// <summary>Maps GetMyTables/GetTableSamples/GetTableJudges/FixOrder (contracts/rest-api.md §Judge workspace) — JUDGE-only.</summary>
internal static class Setup
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/me/tables")
            .RequireAuthorization(Policies.Judge)
            .WithTags("TastingOrder");

        GetMyTables.Endpoint.Map(group);
        GetTableSamples.Endpoint.Map(group);
        GetTableJudges.Endpoint.Map(group);
        FixOrder.Endpoint.Map(group);
    }
}
