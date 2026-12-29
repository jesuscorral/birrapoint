using System.Text.RegularExpressions;
using BirraPoint.Api.IntegrationTests.TestHost;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.Auth;

/// <summary>Pins the anonymous surface (FR-191, Constitution VII): a new anonymous endpoint fails here. The
/// OpenAPI document is mapped in Development only, so it is not part of this host.</summary>
public sealed partial class AnonymousEndpointsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public void OnlyHealthChecksPublicCompetitionReadsAndTheSignedWebhookAreAnonymous()
    {
        var anonymous = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(Describe)
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            [
                "* /alive",
                "* /health",
                "GET /api/v1/public/competitions",
                "GET /api/v1/public/competitions/{slug}",
                // Only with the simulated provider, which production refuses (FR-212).
                "POST /api/v1/simulated-payments/{checkoutId}/{outcome}",
                "POST /api/v1/webhooks/stripe",
            ],
            anonymous);
    }

    private static string Describe(Endpoint endpoint)
    {
        var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods;
        var route = (endpoint as RouteEndpoint)?.RoutePattern.RawText ?? endpoint.DisplayName ?? string.Empty;
        var path = "/" + RouteConstraint().Replace(route, "{${name}}").Trim('/');
        return $"{(methods is { Count: > 0 } ? string.Join(',', methods) : "*")} {path}";
    }

    [GeneratedRegex(@"\{(?<name>\w+)[^}]*\}", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex RouteConstraint();
}
