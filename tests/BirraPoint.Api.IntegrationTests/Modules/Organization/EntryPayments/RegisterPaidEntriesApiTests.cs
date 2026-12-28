using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.Modules.Organization.Entries;
using BirraPoint.Api.IntegrationTests.TestHost;
using BuildingBlocks.Payments;
using Microsoft.EntityFrameworkCore;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.EntryPayments.PaidEntriesApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.EntryPayments;

/// <summary>Registering in a competition with a price (US69, FR-293 to FR-301).</summary>
public sealed class RegisterPaidEntriesApiTests(ApiFactory factory) : IClassFixture<ApiFactory>, IDisposable
{
    private FaultyPaymentGateway Gateway => FaultyPaymentGateway.Of(factory);

    public void Dispose()
    {
        Gateway.Fault = null;
        Gateway.OnCheckoutRequested = null;
    }

    [Fact]
    public async Task TheBeersWaitForOnePaymentOfTheExactAmount()
    {
        var (organizer, accountId) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        var account = NewAccount();
        using var brewer = ClientFor(factory, account);

        using var response = await EntriesApi.PostAsync(brewer, competition.Slug, await PaidFormAsync(brewer, competition, beers: 2));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.Equal(["entries", "payment"], Keys(body));
        Assert.Equal(["checkoutUrl", "id"], Keys(body.GetProperty("payment")));
        Assert.All(body.GetProperty("entries").EnumerateArray(), e => Assert.Equal("PendingPayment", e.GetProperty("status").GetString()));

        var id = body.GetProperty("payment").GetProperty("id").GetGuid();
        var sent = Assert.Single(Gateway.CheckoutRequests, r => r.ConnectedAccountId == accountId);
        Assert.Equal((850L, 2, "EUR", (long?)null), (sent.AmountPerUnitCents, sent.Quantity, sent.Currency, sent.ApplicationFeeCents));
        Assert.Equal($"http://localhost:4200/brewer/payments/{id}?checkout=success", sent.SuccessUrl.AbsoluteUri);
        Assert.Equal($"http://localhost:4200/brewer/payments/{id}?checkout=cancel", sent.CancelUrl.AbsoluteUri);
        var stored = await StoredAsync(factory, id);
        Assert.Equal((850, 2, accountId), (stored.UnitPriceCents, stored.Quantity, stored.StripeAccountId));

        // Nothing of the provider or of the blind tasting reaches the brewer, and nothing personal the audit log.
        var raw = body.GetRawText();
        Assert.DoesNotContain(accountId, raw, StringComparison.Ordinal);
        Assert.All(await EntriesAsync(factory, competition.Id), e => Assert.DoesNotContain(e.BlindCode, raw, StringComparison.Ordinal));
        var (action, actor, data) = Assert.Single(await AuditAsync(factory, id));
        Assert.Equal(("EntryPaymentCreated", account.Sub), (action, actor));
        Assert.DoesNotContain(account.Email, data, StringComparison.Ordinal);

        // No email until it is paid.
        await AssertEmailCountAsync(factory, account.Email, 0);
    }

    [Fact]
    public async Task WhoWorksWithRegisteredBeersDoesNotSeePendingOnes()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var payment = await RegisterPaidAsync(brewer, competition);

        var listed = await GetJsonAsync(organizer, $"/api/v1/competitions/{competition.Id}/entries");
        using var seated = await MyBeersApi.SeatAsync(organizer, competition.Id, payment.Beers[0]);

        Assert.DoesNotContain(payment.Beers[0].ToString(), listed.GetRawText(), StringComparison.Ordinal);
        Assert.False(seated.IsSuccessStatusCode);
    }

    [Fact]
    public async Task TheAmountIsNeverTakenFromTheRequest()
    {
        var (organizer, accountId) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());

        foreach (var altered in new int?[] { 1, 0, null, -850 })
        {
            using var refused = await EntriesApi.PostAsync(brewer, competition.Slug, await PaidFormAsync(brewer, competition, seenPrice: altered));
            var problem = await AssertProblemAsync(refused, HttpStatusCode.Conflict, "price-changed");
            Assert.Equal(Price, problem.GetProperty("pricePerBeerCents").GetInt32());
        }

        var body = await PaidFormAsync(brewer, competition);
        body["totalCents"] = 1;
        body["amount"] = 1;
        body["quantity"] = 0;
        using var accepted = await EntriesApi.PostAsync(brewer, competition.Slug, body);

        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
        var sent = Assert.Single(Gateway.CheckoutRequests, r => r.ConnectedAccountId == accountId);
        Assert.Equal((850L, 1), (sent.AmountPerUnitCents, sent.Quantity));
    }

    [Fact]
    public async Task AFreeCompetitionRegistersAtOnceAndRefusesAPriceThatIsGone()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());

        using var stale = await EntriesApi.PostAsync(brewer, competition.Slug, await PaidFormAsync(brewer, competition));
        using var response = await RegisterAsync(brewer, competition.Slug, [Beer(competition)]);

        var problem = await AssertProblemAsync(stale, HttpStatusCode.Conflict, "price-changed");
        Assert.Equal(JsonValueKind.Null, problem.GetProperty("pricePerBeerCents").ValueKind);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("payment").ValueKind);
        Assert.Equal("Registered", body.GetProperty("entries")[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task SendingTheSameFormAgainLeadsToTheSamePayment()
    {
        var (organizer, accountId) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var body = await PaidFormAsync(brewer, competition, beers: 2);

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => EntriesApi.PostAsync(brewer, competition.Slug, body)));

        var payments = new HashSet<string>(StringComparer.Ordinal);
        foreach (var response in responses)
        {
            Assert.True(response.IsSuccessStatusCode, response.StatusCode.ToString());
            payments.Add((await JsonAsync(response)).GetProperty("payment").GetRawText());
            response.Dispose();
        }

        Assert.Single(payments);
        Assert.Equal(1, await PaymentCountAsync(factory, competition.Id));
        Assert.Equal(2, (await EntriesAsync(factory, competition.Id)).Count);
        // Sends that cross may ask twice, always for the same page.
        Assert.Single(Gateway.CheckoutRequests.Where(r => r.ConnectedAccountId == accountId).Select(r => (r.IdempotencyKey, r.ExpiresAt)).Distinct());
    }

    [Theory]
    [InlineData(PaymentError.ProviderUnavailable, true)]
    [InlineData(PaymentError.Rejected, false)]
    public async Task IfThePageCannotBeOpenedNothingStaysReserved(PaymentError error, bool retryable)
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer, entryLimit: 1);
        using var brewer = ClientFor(factory, NewAccount());
        var body = await PaidFormAsync(brewer, competition);
        Gateway.Fault = error;

        using var failed = await EntriesApi.PostAsync(brewer, competition.Slug, body);
        Gateway.Fault = null;

        var problem = await AssertProblemAsync(failed, HttpStatusCode.ServiceUnavailable, "payments-unavailable");
        Assert.Equal(retryable, problem.GetProperty("retryable").GetBoolean());
        Assert.Empty(await EntriesAsync(factory, competition.Id));
        Assert.Equal(0, await PaymentCountAsync(factory, competition.Id));

        // The same form, unchanged, can be sent again.
        using var retried = await EntriesApi.PostAsync(brewer, competition.Slug, body);
        Assert.Equal(HttpStatusCode.Created, retried.StatusCode);
    }

    [Fact]
    public async Task WhileAnotherSendOpensThePageTheReservationStays()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var body = await PaidFormAsync(brewer, competition);
        Gateway.Fault = PaymentError.AlreadyInProgress;

        using var response = await EntriesApi.PostAsync(brewer, competition.Slug, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var payment = (await JsonAsync(response)).GetProperty("payment");
        var id = payment.GetProperty("id").GetGuid();
        using var tooSoon = await PaidEntriesApi.PostAsync(brewer, id, "checkout");
        Gateway.Fault = null;
        using var continued = await PaidEntriesApi.PostAsync(brewer, id, "checkout");

        Assert.Equal(JsonValueKind.Null, payment.GetProperty("checkoutUrl").ValueKind);
        var problem = await AssertProblemAsync(tooSoon, HttpStatusCode.ServiceUnavailable, "payments-unavailable");
        Assert.True(problem.GetProperty("retryable").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, continued.StatusCode);
        Assert.Single(await EntriesAsync(factory, competition.Id));
    }

    [Fact]
    public async Task ThePageIsKeptEvenIfTheBrewerLeavesWhileItOpens()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var body = await PaidFormAsync(brewer, competition);
        using var leaving = new CancellationTokenSource();
        var id = Guid.Empty;
        Gateway.OnCheckoutRequested = async request =>
        {
            id = Guid.Parse(request.Metadata["payment"]);
            await leaving.CancelAsync();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => brewer.PostAsJsonAsync($"/api/v1/competitions/by-slug/{competition.Slug}/entries", body, leaving.Token));

        for (var i = 0; i < 50 && (await StoredAsync(factory, id)).CheckoutId is null; i++)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        Assert.NotNull((await StoredAsync(factory, id)).CheckoutId);
    }

    [Fact]
    public async Task AFormWhosePageWasNeverOpenedIsResumedOrStartedAgain()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var body = await PaidFormAsync(brewer, competition);
        using var first = await EntriesApi.PostAsync(brewer, competition.Slug, body);
        var id = (await JsonAsync(first)).GetProperty("payment").GetProperty("id").GetGuid();
        await ForgetPageAsync(id);

        using var resumed = await EntriesApi.PostAsync(brewer, competition.Slug, body);
        Assert.Equal(HttpStatusCode.OK, resumed.StatusCode);
        Assert.Equal(id, (await JsonAsync(resumed)).GetProperty("payment").GetProperty("id").GetGuid());

        // Later the provider would refuse its time limit: the reservation gives way to a new one.
        await ForgetPageAsync(id);
        await ElapseAsync(factory, id, 5);
        using var restarted = await EntriesApi.PostAsync(brewer, competition.Slug, body);

        Assert.Equal(HttpStatusCode.Created, restarted.StatusCode);
        Assert.NotEqual(id, (await JsonAsync(restarted)).GetProperty("payment").GetProperty("id").GetGuid());
        Assert.Single(await EntriesAsync(factory, competition.Id));
    }

    [Fact]
    public async Task APaymentCancelledWhileItsPageOpensCannotBePaid()
    {
        var (organizer, accountId) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        Gateway.OnCheckoutRequested = async request =>
        {
            using var cancelled = await PaidEntriesApi.PostAsync(brewer, Guid.Parse(request.Metadata["payment"]), "cancel");
            Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
        };

        using var response = await EntriesApi.PostAsync(brewer, competition.Slug, await PaidFormAsync(brewer, competition));

        Assert.Equal(JsonValueKind.Null, (await JsonAsync(response)).GetProperty("payment").GetProperty("checkoutUrl").ValueKind);
        Gateway.OnCheckoutRequested = null;
        var sent = Assert.Single(Gateway.CheckoutRequests, r => r.ConnectedAccountId == accountId);
        var page = await Gateway.CreateCheckoutAsync(sent, TestContext.Current.CancellationToken);
        Assert.Equal(CheckoutState.Expired, await Gateway.GetCheckoutStateAsync(accountId, page.Id, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PlacesAreHeldUntilTheTimeLimitAndNotAfterwards()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer, entryLimit: 1);
        using var first = ClientFor(factory, NewAccount());
        using var second = ClientFor(factory, NewAccount());
        var payment = await RegisterPaidAsync(first, competition);

        var full = await FormAsync(second, competition.Slug);
        using var refused = await EntriesApi.PostAsync(second, competition.Slug, await PaidFormAsync(second, competition));
        await ElapseAsync(factory, payment.Id, 36);
        var open = await FormAsync(second, competition.Slug);

        Assert.Equal("Full", full.GetProperty("registrationState").GetString());
        Assert.Equal(0, full.GetProperty("placesLeft").GetInt32());
        await AssertProblemAsync(refused, HttpStatusCode.Conflict, "entry-limit-reached");
        Assert.Equal("Open", open.GetProperty("registrationState").GetString());
        await RegisterPaidAsync(second, competition);
    }

    [Fact]
    public async Task TheTenBeersOfABrewerIncludeThePendingOnes()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        await RegisterPaidAsync(brewer, competition, beers: 8);

        using var response = await EntriesApi.PostAsync(brewer, competition.Slug, await PaidFormAsync(brewer, competition, beers: 3));

        var problem = await AssertProblemAsync(response, HttpStatusCode.Conflict, "entry-limit-reached");
        Assert.Equal(("brewer", 2), (problem.GetProperty("scope").GetString(), problem.GetProperty("available").GetInt32()));
        Assert.Equal(2, (await FormAsync(brewer, competition.Slug)).GetProperty("beersLeft").GetInt32());
    }

    [Fact]
    public async Task ManyFormsForTheLastPlacesNeverOversell()
    {
        const int Places = 5;
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer, entryLimit: Places);
        var brewers = Enumerable.Range(0, 20).Select(_ => ClientFor(factory, NewAccount())).ToList();
        var bodies = new List<object>();
        foreach (var brewer in brewers)
        {
            bodies.Add(await PaidFormAsync(brewer, competition));
        }

        var responses = await Task.WhenAll(brewers.Zip(bodies, (brewer, body) => EntriesApi.PostAsync(brewer, competition.Slug, body)));

        Assert.Equal(Places, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(20 - Places, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(Places, (await EntriesAsync(factory, competition.Id)).Count);
        brewers.ForEach(b => b.Dispose());
    }

    [Fact]
    public async Task RegistrationIsPausedWhileTheAccountCannotCharge()
    {
        var (organizer, accountId) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var body = await PaidFormAsync(brewer, competition);
        await SetChargesAsync(factory, accountId, enabled: false);

        var form = await FormAsync(brewer, competition.Slug);
        using var refused = await EntriesApi.PostAsync(brewer, competition.Slug, body);
        await SetChargesAsync(factory, accountId, enabled: true);
        using var accepted = await EntriesApi.PostAsync(brewer, competition.Slug, body);

        Assert.True(form.GetProperty("paymentsPaused").GetBoolean());
        await AssertProblemAsync(refused, HttpStatusCode.Conflict, "payments-paused");
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
    }

    [Fact]
    public async Task ACategoryIsInUseWhileItsBeersHoldTheirPlace()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var payment = await RegisterPaidAsync(brewer, competition);
        string[] dark = ["20C"];
        var onlyDark = new { categories = new[] { new { name = "Oscuras", displayOrder = 0, styleCodes = dark } } };
        var path = $"/api/v1/competitions/{competition.Id}/categories";

        using var refused = await organizer.PutAsJsonAsync(path, onlyDark, TestContext.Current.CancellationToken);
        await ElapseAsync(factory, payment.Id, 36);
        using var accepted = await organizer.PutAsJsonAsync(path, onlyDark, TestContext.Current.CancellationToken);

        await AssertProblemAsync(refused, HttpStatusCode.Conflict, "category-in-use");
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    /// <summary>As if the process had stopped between the reservation and the page.</summary>
    private async Task ForgetPageAsync(Guid paymentId)
    {
        await using var db = TestDb.Connect(factory.ConnectionString);
        await db.Organization.EntryPayments.Where(p => p.Id == paymentId).ExecuteUpdateAsync(
            set => set.SetProperty(p => p.CheckoutId, (string?)null).SetProperty(p => p.CheckoutUrl, (string?)null),
            TestContext.Current.CancellationToken);
    }
}
