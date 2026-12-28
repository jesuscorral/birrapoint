using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Errors;

namespace BirraPoint.Api.UnitTests.Modules.Organization.Domain;

/// <summary>The price per beer: it needs an account that can charge (FR-290) and is fixed from the first beer (FR-291).</summary>
public sealed class CompetitionPriceTests
{
    private static CompetitionDetails Details(int? price, string name = "Spring Open") => new(
        name, "Town hall", new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 2), null, null, null,
        new DateOnly(2026, 3, 1), new DateOnly(2026, 4, 1), price);

    private static Competition With(int? price) => new(Details(price), "organizer-sub", null, canCharge: price is not null);

    private static OrganizationError ErrorOf(Action action) => Assert.Throws<OrganizationException>(action).ErrorType;

    [Fact]
    public void AZeroPriceMeansFreeAndNeedsNoAccount()
    {
        var competition = new Competition(Details(0), "organizer-sub", null);
        competition.Publish(hasCategoryWithStyles: true, "spring-open");

        Assert.Null(competition.PricePerBeerCents);
        Assert.Equal(CompetitionState.Active, competition.State);
    }

    [Fact]
    public void APriceNeedsAnAccountThatCanCharge()
    {
        Assert.Equal(OrganizationError.PaymentAccountRequired, ErrorOf(() => _ = new Competition(Details(850), "organizer-sub", null)));
        Assert.Equal(OrganizationError.PaymentAccountRequired, ErrorOf(() => With(null).Update(Details(850))));
        Assert.Equal(OrganizationError.PaymentAccountRequired, ErrorOf(() => With(850).Publish(hasCategoryWithStyles: true, "slug")));
        Assert.Equal(850, With(850).PricePerBeerCents);
    }

    [Fact]
    public void OtherDetailsChangeWhateverTheAccountAndTheBeers()
    {
        var competition = With(850);

        competition.Update(Details(850, "Renamed"), canCharge: false, hasBeers: true);

        Assert.Equal("Renamed", competition.Name);
        Assert.Equal(850, competition.PricePerBeerCents);
    }

    [Theory]
    [InlineData(850, 900)]
    [InlineData(850, null)]
    [InlineData(null, 850)]
    public void ThePriceIsFixedWhileThereAreBeers(int? before, int? after)
    {
        var competition = With(before);

        Assert.Equal(OrganizationError.PriceLocked, ErrorOf(() => competition.Update(Details(after), canCharge: true, hasBeers: true)));
        Assert.Equal(before, competition.PricePerBeerCents);

        competition.Update(Details(after), canCharge: true, hasBeers: false);
        Assert.Equal(after, competition.PricePerBeerCents);
    }
}
