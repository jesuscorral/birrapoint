using System.Net;
using System.Net.Http.Json;
using BirraPoint.Api.IntegrationTests.TestHost;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.EntryPayments.PaidEntriesApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.EntryPayments;

/// <summary>The price per beer of a competition (US68, FR-289 to FR-292).</summary>
public sealed class CompetitionPriceApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task APriceIsShownWhereBrewersLook()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        using var anonymous = factory.CreateClient();

        var form = await FormAsync(brewer, competition.Slug);
        var detail = await GetJsonAsync(anonymous, $"/api/v1/public/competitions/{competition.Slug}");

        Assert.Equal(Price, form.GetProperty("pricePerBeerCents").GetInt32());
        Assert.False(form.GetProperty("paymentsPaused").GetBoolean());
        Assert.Equal(Price, detail.GetProperty("pricePerBeerCents").GetInt32());
        var (action, _, data) = Assert.Single(await AuditAsync(factory, competition.Id), a => a.Action == "CompetitionPriceChanged");
        Assert.NotNull(action);
        Assert.Contains("850", data, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(49)]
    [InlineData(50_001)]
    public async Task APriceOutsideTheLimitsIsInvalid(int price)
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishAsync(organizer);

        using var response = await SetPriceAsync(organizer, competition.Id, price);

        Assert.Contains("pricePerBeerCents", await AssertInvalidAsync(response), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WithoutAnAccountOnlyAFreeCompetitionIsPossible()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);

        using var refused = await SetPriceAsync(organizer, competition.Id, Price);
        using var free = await SetPriceAsync(organizer, competition.Id, 0);
        using var created = await organizer.PostAsJsonAsync(
            "/api/v1/competitions",
            new { name = "De pago", venue = "Aquí", startDate = "2027-05-01", endDate = "2027-05-02", pricePerBeerCents = Price },
            TestContext.Current.CancellationToken);

        await AssertProblemAsync(refused, HttpStatusCode.Conflict, "payment-account-required");
        await AssertProblemAsync(created, HttpStatusCode.Conflict, "payment-account-required");
        Assert.Equal(HttpStatusCode.OK, free.StatusCode);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await JsonAsync(free)).GetProperty("pricePerBeerCents").ValueKind);
    }

    [Fact]
    public async Task ADisabledAccountStopsPublishingAndNewPricesButNotOtherChanges()
    {
        var (organizer, accountId) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        using var created = await organizer.PostAsJsonAsync(
            "/api/v1/competitions",
            new
            {
                name = $"Cata {Guid.NewGuid():N}",
                venue = "Aquí",
                startDate = "2027-05-01",
                endDate = "2027-05-02",
                registrationStart = "2027-01-01",
                registrationEnd = "2027-02-01",
                pricePerBeerCents = Price,
            },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await JsonAsync(created)).GetProperty("id").GetGuid();
        await SetChargesAsync(factory, accountId, enabled: false);

        using var published = await PublishableCompetition.TransitionStateAsync(organizer, id, "Active");
        using var repriced = await SetPriceAsync(organizer, id, 900);
        using var renamed = await SetPriceAsync(organizer, id, Price, name: "Otro nombre");

        await AssertProblemAsync(published, HttpStatusCode.Conflict, "payment-account-required");
        await AssertProblemAsync(repriced, HttpStatusCode.Conflict, "payment-account-required");
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);

        await SetChargesAsync(factory, accountId, enabled: true);
        using var retried = await PublishableCompetition.TransitionStateAsync(organizer, id, "Active");
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
    }

    [Fact]
    public async Task ThePriceIsFixedWhileABeerHoldsItsPlace()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var payment = await RegisterPaidAsync(brewer, competition);

        using var locked = await SetPriceAsync(organizer, competition.Id, 900);
        using var renamed = await SetPriceAsync(organizer, competition.Id, Price, name: "Otro nombre");
        await ElapseAsync(factory, payment.Id, 36);
        using var changed = await SetPriceAsync(organizer, competition.Id, 900);

        await AssertProblemAsync(locked, HttpStatusCode.Conflict, "price-locked");
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
    }
}
