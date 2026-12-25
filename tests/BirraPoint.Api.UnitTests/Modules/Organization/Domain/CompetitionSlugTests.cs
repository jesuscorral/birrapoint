using BirraPoint.Organization.Domain;

namespace BirraPoint.Api.UnitTests.Modules.Organization.Domain;

/// <summary>The public identifier derived from a competition's name (FR-184).</summary>
public sealed class CompetitionSlugTests
{
    [Theory]
    [InlineData("Copa de Primavera", "copa-de-primavera")]
    [InlineData("  Cerveza Ñandú: ¡Edición! 2026  ", "cerveza-nandu-edicion-2026")]
    [InlineData("A -- B__C", "a-b-c")]
    [InlineData("🍺🍺 !!!", "concurso")]
    [InlineData("", "concurso")]
    public void FromNameKeepsUnaccentedLowerCaseWordsJoinedBySingleHyphens(string name, string expected) =>
        Assert.Equal(expected, CompetitionSlug.FromName(name));

    [Fact]
    public void FromNameIsCutToEightyCharactersWithoutATrailingHyphen()
    {
        var slug = CompetitionSlug.FromName($"{new string('a', 79)} {new string('b', 20)}");

        Assert.Equal(new string('a', 79), slug);
    }

    [Fact]
    public void FirstFreeNumbersTheSlugFromTwoWhenItIsTaken()
    {
        Assert.Equal("copa", CompetitionSlug.FirstFree("copa", new HashSet<string>()));
        Assert.Equal("copa-2", CompetitionSlug.FirstFree("copa", new HashSet<string> { "copa" }));
        Assert.Equal("copa-4", CompetitionSlug.FirstFree("copa", new HashSet<string> { "copa", "copa-2", "copa-3" }));
    }
}
