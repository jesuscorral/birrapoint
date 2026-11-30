using BirraPoint.Organization.Features.Competitions;
using BirraPoint.Organization.Features.Import;
using BirraPoint.Organization.Features.Judges;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization;

public static class OrganizationModuleEndpoints
{
    public static IEndpointRouteBuilder MapOrganizationModule(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapCompetitionsEndpoints();
        endpoints.MapImportEndpoints();
        endpoints.MapJudgesEndpoints();

        return endpoints;
    }
}
