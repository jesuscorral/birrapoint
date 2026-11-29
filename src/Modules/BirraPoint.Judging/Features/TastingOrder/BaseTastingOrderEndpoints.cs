using BirraPoint.Common.Security;
using BirraPoint.Judging.Features.TastingOrder.Features.FixOrder;
using BirraPoint.Judging.Features.TastingOrder.Features.GetMyTables;
using BirraPoint.Judging.Features.TastingOrder.Features.GetTableJudges;
using BirraPoint.Judging.Features.TastingOrder.Features.GetTableSamples;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Judging.Features.TastingOrder;

/// <summary>Maps GetMyTables/GetTableSamples/FixOrder (contracts/rest-api.md §Judge workspace) — JUDGE-only.</summary>
internal static class BaseTastingOrderEndpoints
{
    public static IEndpointRouteBuilder MapTastingOrderEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/me/tables")
            .RequireAuthorization(Policies.Judge)
            .WithTags("TastingOrder");

        group.MapGetMyTablesEndpoint()
            .MapGetTableSamplesEndpoint()
            .MapGetTableJudgesEndpoint()
            .MapFixOrderEndpoint();

        return endpoints;
    }
}
