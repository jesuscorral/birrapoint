using BirraPoint.Judging.Features.Evaluations;
using BirraPoint.Judging.Features.Monitoring;
using BirraPoint.Judging.Features.Tables;
using BirraPoint.Judging.Features.TastingOrder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
namespace BirraPoint.Judging;

public static class JudgingModuleEndpoints
{
    public static IEndpointRouteBuilder MapJudgingModule(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapTablesEndpoints();
        endpoints.MapTastingOrderEndpoints();
        endpoints.MapEvaluationsEndpoints();
        endpoints.MapMonitoringEndpoints();

        return endpoints;
    }
}
