using BirraPoint.Api.IntegrationTests.TestHost;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Judges;

/// <summary>The organizer has no way left to create, invite or import judges: of every address about the judges of a
/// competition, only the list remains (FR-326).</summary>
public sealed class JudgeEndpointsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public void OnlyTheListOfJudgesRemains()
    {
        var addresses = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith("/api/v1/competitions/{competitionId:guid}/", StringComparison.Ordinal) == true)
            .SelectMany(e => e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Select(m => $"{m} {e.RoutePattern.RawText}"))
            .Where(address => address.Split('/').Contains("judges", StringComparer.Ordinal));

        Assert.Equal(["GET /api/v1/competitions/{competitionId:guid}/judges/"], addresses);
    }
}
