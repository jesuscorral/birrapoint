using BirraPoint.Organization.Domain;

namespace BirraPoint.Api.UnitTests.Modules.Organization.Domain;

public sealed class EntryRulesTests
{
    [Fact]
    public void CollaboratorsAreNormalizedAndWithoutRepeatsOrTheBrewersOwnAddresses()
    {
        var result = EntryRules.NormalizeCollaborators(
            ["  Ana@Brew.Example ", "ana@brew.example", "BREWER@brew.example", "", "bo@brew.example"],
            ["brewer@brew.example", null]);

        Assert.Equal(["ana@brew.example", "bo@brew.example"], result);
    }

    [Fact]
    public void NoCollaboratorsGivesAnEmptyList() =>
        Assert.Empty(EntryRules.NormalizeCollaborators(null, ["brewer@brew.example"]));

    [Theory]
    [InlineData("a@b.es", true)]
    [InlineData("a@b", false)]
    [InlineData("a b@c.es", false)]
    public void EmailsAreCheckedForShape(string email, bool expected) =>
        Assert.Equal(expected, EntryRules.IsWellFormedEmail(email));
}
