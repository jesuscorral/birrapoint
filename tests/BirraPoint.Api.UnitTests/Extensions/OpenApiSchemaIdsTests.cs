using BirraPoint.Host.Extensions;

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

    [Fact]
    public void GenericTypesGetABacktickFreeIdPerTypeArgument()
    {
        var ofOne = OpenApiSchemaIds.FromNamespace(typeof(IPage<IItemOne>));
        var ofTwo = OpenApiSchemaIds.FromNamespace(typeof(IPage<IItemTwo>));

        Assert.DoesNotContain('`', ofOne);
        Assert.Matches("^[A-Za-z0-9]+$", ofOne);
        Assert.NotEqual(ofOne, ofTwo);
        Assert.Contains("IItemOne", ofOne, StringComparison.Ordinal);
        Assert.Contains("IItemTwo", ofTwo, StringComparison.Ordinal);
    }

    [Fact]
    public void NestedTypesIncludeTheirDeclaringTypeName()
    {
        var id = OpenApiSchemaIds.FromNamespace(typeof(IOuter.IInner));

        Assert.Contains("IOuter", id, StringComparison.Ordinal);
        Assert.EndsWith("IOuterIInner", id, StringComparison.Ordinal);
        Assert.NotEqual(OpenApiSchemaIds.FromNamespace(typeof(IOuter.IInner)), OpenApiSchemaIds.FromNamespace(typeof(IOtherOuter.IInner)));
    }
}

internal interface IItemOne
{
    int Value { get; }
}

internal interface IItemTwo
{
    int Value { get; }
}

internal interface IPage<T>
{
    T? Item { get; }
}

internal interface IOuter
{
    internal interface IInner
    {
        int Value { get; }
    }
}

internal interface IOtherOuter
{
    internal interface IInner
    {
        int Value { get; }
    }
}
