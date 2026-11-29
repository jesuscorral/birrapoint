using BirraPoint.Common.Security;
using BirraPoint.Judging.Features.Tables.Features.CreateTable;
using BirraPoint.Judging.Features.Tables.Features.ListTables;
using BirraPoint.Judging.Features.Tables.Features.UpdateTable;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Judging.Features.Tables;

internal static class BaseTablesEndpoints
{
    public static IEndpointRouteBuilder MapTablesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/competitions/{competitionId:guid}/tables")
            .RequireAuthorization(Policies.Organizer)
            .WithTags("Tables");

        group.MapCreateTableEndpoint()
            .MapUpdateTableEndpoint()
            .MapListTablesEndpoint();

        return endpoints;
    }
}
