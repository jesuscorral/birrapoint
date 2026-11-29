using System.Text.Json;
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
    }
}
