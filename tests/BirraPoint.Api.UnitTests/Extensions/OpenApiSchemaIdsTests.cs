using BirraPoint.Api.Extensions;

namespace BirraPoint.Api.UnitTests.Extensions;

public sealed class OpenApiSchemaIdsTests
{
    [Fact]
    public void SliceTypesGetAnIdBuiltFromTheirNamespace()
    {
        Assert.Equal("CatalogStylesGetResponse", OpenApiSchemaIds.FromNamespace(typeof(BirraPoint.Catalog.Styles.Get.Response)));
        Assert.Equal("CatalogStylesListResponse", OpenApiSchemaIds.FromNamespace(typeof(BirraPoint.Catalog.Styles.List.Response)));
    }

    [Fact]
    public void SameNamedTypesOfDifferentSlicesDoNotCollide()
    {
        Assert.NotEqual(
            OpenApiSchemaIds.FromNamespace(typeof(BirraPoint.Catalog.Styles.Get.Response)),
            OpenApiSchemaIds.FromNamespace(typeof(BirraPoint.Catalog.Styles.List.Response)));
    }
}
