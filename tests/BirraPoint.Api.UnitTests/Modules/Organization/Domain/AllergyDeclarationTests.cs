using BirraPoint.Organization.Domain;

namespace BirraPoint.Api.UnitTests.Modules.Organization.Domain;

/// <summary>The allergy declaration of a judge (FR-251, FR-253).</summary>
public sealed class AllergyDeclarationTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 4, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ADeclarationKeepsItsConsentAndEachAllergenOnce()
    {
        var declaration = AllergyDeclaration.Create(
            [Allergen.Milk, Allergen.Gluten, Allergen.Milk], "  Kiwi  ", "v1", Now);

        Assert.NotNull(declaration);
        Assert.Equal([Allergen.Gluten, Allergen.Milk], declaration.Allergens);
        Assert.Equal("Kiwi", declaration.Other);
        Assert.Equal(Now, declaration.ConsentAt);
        Assert.Equal("v1", declaration.ConsentVersion);
    }

    [Fact]
    public void TheOtherTextAloneIsADeclaration() =>
        Assert.NotNull(AllergyDeclaration.Create([], "Kiwi", "v1", Now));

    [Fact]
    public void NothingDeclaredIsNoDeclarationAndNeedsNoConsent() =>
        Assert.Null(AllergyDeclaration.Create([], "   ", consentVersion: null, Now));

    [Fact]
    public void ADeclarationWithoutConsentCannotExist() =>
        Assert.Throws<ArgumentException>(() => AllergyDeclaration.Create([Allergen.Eggs], null, consentVersion: null, Now));

    [Fact]
    public void TheOtherTextTakesAtMost200Characters()
    {
        Assert.NotNull(AllergyDeclaration.Create([], new string('a', 200), "v1", Now));
        Assert.Throws<ArgumentException>(() => AllergyDeclaration.Create([], new string('a', 201), "v1", Now));
    }
}
