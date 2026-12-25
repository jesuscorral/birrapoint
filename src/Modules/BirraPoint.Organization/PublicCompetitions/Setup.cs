using BirraPoint.Common.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.PublicCompetitions;

/// <summary>Maps the anonymous, read-only endpoints of published competitions (contracts/rest-api.md §Public
/// competitions): the only anonymous operations besides health and OpenAPI (FR-191), rate limited per client (FR-192).</summary>
internal static class Setup
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/public/competitions")
            .AllowAnonymous()
            .RequireRateLimiting(Policies.PublicReadRateLimit)
            .WithTags("Public competitions");

        List.Endpoint.Map(group);
        GetBySlug.Endpoint.Map(group);
    }
}
