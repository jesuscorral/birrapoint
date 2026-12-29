using BirraPoint.Api.IntegrationTests.TestHost;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Entries;

/// <summary>A brewer's registration is the only source of a beer: the organizer reads the beers of a competition and has
/// no way left to import them (FR-334).</summary>
public sealed class EntryEndpointsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public void TheOrganizerCanOnlyReadBeers()
    {
        var addresses = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith("/api/v1/competitions/{competitionId:guid}/", StringComparison.Ordinal) == true)
            .SelectMany(e => e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Select(m => $"{m} {e.RoutePattern.RawText}"))
            .Where(address => address.Split('/') is var parts
                && (parts.Contains("entries", StringComparer.Ordinal) || parts.Contains("registrations", StringComparer.Ordinal)
                    || parts.Contains("imports", StringComparer.Ordinal)));

        Assert.Equal(
            [
                "GET /api/v1/competitions/{competitionId:guid}/entries/",
                "GET /api/v1/competitions/{competitionId:guid}/entries/{entryId:guid}/evaluations",
                "GET /api/v1/competitions/{competitionId:guid}/registrations/",
                "GET /api/v1/competitions/{competitionId:guid}/registrations/export",
            ],
            addresses.Order(StringComparer.Ordinal));
    }
}
