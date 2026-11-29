using System.Text.Json;
using System.Text.RegularExpressions;
using BirraPoint.Api.IntegrationTests.TestHost;
using Microsoft.AspNetCore.Hosting;

namespace BirraPoint.Api.IntegrationTests.Modules.Catalog.Integration;

/// <summary>Published OpenAPI document: module slice types get namespace-based schema ids through the
/// <c>CreateSchemaReferenceId</c> hook in Program.cs (R-141-04, FR-108), not the colliding <c>Response</c> default.</summary>
public sealed class OpenApiSchemaIdsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task OpenApiDocumentNamesCatalogSliceSchemasFromTheirNamespace()
    {
        // The document is only mapped in Development.
        using var devFactory = factory.WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
        using var client = devFactory.CreateClient();

        var json = await client.GetStringAsync(new Uri("/openapi/v1.json", UriKind.Relative), TestContext.Current.CancellationToken);

        using var doc = JsonDocument.Parse(json);
        var schemas = doc.RootElement.GetProperty("components").GetProperty("schemas");
        Assert.True(schemas.TryGetProperty("CatalogStylesGetResponse", out _));
        Assert.True(schemas.TryGetProperty("CatalogStylesListResponse", out _));
        Assert.False(schemas.TryGetProperty("StyleDetailDto", out _));
        Assert.False(schemas.TryGetProperty("StyleSummaryDto", out _));
        Assert.True(schemas.TryGetProperty("PublicationDispatchGetStatusResponse", out _));
        Assert.False(schemas.TryGetProperty("DispatchStatusDto", out _));
    }

    [Fact]
    public async Task OpenApiDocumentHasNoBareSliceTypeSchemaIds()
    {
        // A module missing from the host's module list falls back to the default id; same-named slice types
        // then get silently renamed (Response2) instead of failing.
        using var devFactory = factory.WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
        using var client = devFactory.CreateClient();

        var json = await client.GetStringAsync(new Uri("/openapi/v1.json", UriKind.Relative), TestContext.Current.CancellationToken);

        using var doc = JsonDocument.Parse(json);
        var bare = doc.RootElement.GetProperty("components").GetProperty("schemas").EnumerateObject()
            .Select(schema => schema.Name)
            .Where(name => Regex.IsMatch(name, @"^(Request|Response)\d*$", RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(1)))
            .ToList();
        Assert.Empty(bare);
    }
}
