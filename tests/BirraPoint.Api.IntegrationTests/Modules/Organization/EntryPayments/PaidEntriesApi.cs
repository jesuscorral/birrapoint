using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.Modules.Organization.Entries;
using BirraPoint.Api.IntegrationTests.Modules.Organization.PaymentAccounts;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Organization.Domain;
using BuildingBlocks.Payments;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.EntryPayments;

/// <summary>Organizers that can charge, competitions with a price and payments, shared by the tests of paid entries.</summary>
internal static class PaidEntriesApi
{
    internal const int Price = 850;

    internal const string PaymentsPath = "/api/v1/me/payments";

    /// <summary>An organizer whose account can charge.</summary>
    internal static async Task<(HttpClient Client, string AccountId)> ChargingOrganizerAsync(ApiFactory factory)
    {
        var account = PaymentAccountApi.NewAccount();
        var client = PaymentAccountApi.ClientFor(factory, account);
        await PaymentAccountApi.ConnectOkAsync(client);
        using var refreshed = await PaymentAccountApi.RefreshAsync(client);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        return (client, (await PaymentAccountApi.StoredAsync(factory, account)).AccountId!);
    }

    /// <summary>The stored status of the account, as a notification would leave it.</summary>
    internal static async Task SetChargesAsync(ApiFactory factory, string accountId, bool enabled)
    {
        await using var db = TestDb.Connect(factory.ConnectionString);
        var organizer = await db.Organizers.SingleAsync(o => o.StripeAccountId == accountId, TestContext.Current.CancellationToken);
        organizer.UpdateStripeStatus(detailsSubmitted: true, chargesEnabled: enabled);
        await db.SaveChangesAsync();
    }

    internal static async Task<EntriesApi.Competition> PublishPaidAsync(HttpClient organizer, int? entryLimit = null)
    {
        var competition = await EntriesApi.PublishAsync(organizer, entryLimit: entryLimit);
        using var priced = await SetPriceAsync(organizer, competition.Id, Price);
        Assert.Equal(HttpStatusCode.OK, priced.StatusCode);
        return competition;
    }

    /// <summary>A full replace of the details, as the wizard does, that only changes the price or the name.</summary>
    internal static async Task<HttpResponseMessage> SetPriceAsync(HttpClient organizer, Guid competitionId, int? price, string? name = null)
    {
        var detail = await EntriesApi.GetJsonAsync(organizer, $"/api/v1/competitions/{competitionId}");
        var body = detail.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value, StringComparer.Ordinal);
        body["pricePerBeerCents"] = price;
        body["name"] = name ?? body["name"];
        return await organizer.PutAsJsonAsync($"/api/v1/competitions/{competitionId}", body, TestContext.Current.CancellationToken);
    }

    internal static async Task<Dictionary<string, object?>> PaidFormAsync(
        HttpClient brewer, EntriesApi.Competition competition, int beers = 1, int? seenPrice = Price)
    {
        var form = await EntriesApi.FormAsync(brewer, competition.Slug);
        return new Dictionary<string, object?>
        {
            ["submissionId"] = Guid.NewGuid(),
            ["brewer"] = EntriesApi.Brewer(),
            ["beers"] = Enumerable.Range(1, beers)
                .Select(i => EntriesApi.Beer(competition, "Cerveza " + i.ToString(CultureInfo.InvariantCulture))).ToArray(),
            ["consent"] = new { accepted = true, version = form.GetProperty("consentVersion").GetString() },
            ["pricePerBeerCents"] = seenPrice,
        };
    }

    /// <summary>Registers and returns the payment's id and the ids of its beers.</summary>
    internal static async Task<(Guid Id, List<Guid> Beers, string CheckoutUrl)> RegisterPaidAsync(
        HttpClient brewer, EntriesApi.Competition competition, int beers = 1)
    {
        using var response = await EntriesApi.PostAsync(brewer, competition.Slug, await PaidFormAsync(brewer, competition, beers));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await EntriesApi.JsonAsync(response);
        var payment = body.GetProperty("payment");
        return (
            payment.GetProperty("id").GetGuid(),
            [.. body.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("id").GetGuid())],
            payment.GetProperty("checkoutUrl").GetString()!);
    }

    internal static Task<JsonElement> PaymentAsync(HttpClient brewer, Guid id) =>
        EntriesApi.GetJsonAsync(brewer, $"{PaymentsPath}/{id}");

    internal static Task<HttpResponseMessage> PostAsync(HttpClient brewer, Guid id, string action) =>
        brewer.PostAsync(Urls.Rel($"{PaymentsPath}/{id}/{action}"), null, TestContext.Current.CancellationToken);

    internal static async Task<EntryPayment> StoredAsync(ApiFactory factory, Guid id)
    {
        await using var db = TestDb.Connect(factory.ConnectionString);
        return await db.Organization.EntryPayments.AsNoTracking().SingleAsync(p => p.Id == id, TestContext.Current.CancellationToken);
    }

    internal static async Task<int> PaymentCountAsync(ApiFactory factory, Guid competitionId)
    {
        await using var db = TestDb.Connect(factory.ConnectionString);
        return await db.Organization.EntryPayments.CountAsync(p => p.CompetitionId == competitionId, TestContext.Current.CancellationToken);
    }

    /// <summary>Moves the payment and its beers into the past, as if this time had gone by.</summary>
    internal static async Task ElapseAsync(ApiFactory factory, Guid paymentId, int minutes)
    {
        await using var db = TestDb.Connect(factory.ConnectionString);
        var token = TestContext.Current.CancellationToken;
        await db.Organization.EntryPayments.Where(p => p.Id == paymentId).ExecuteUpdateAsync(
            set => set.SetProperty(p => p.PayUntil, p => p.PayUntil.AddMinutes(-minutes))
                .SetProperty(p => p.ReservedUntil, p => p.ReservedUntil.AddMinutes(-minutes)), token);
        await db.Organization.BeerEntries.Where(e => e.PaymentId == paymentId).ExecuteUpdateAsync(
            set => set.SetProperty(e => e.ReservedUntil, e => e.ReservedUntil!.Value.AddMinutes(-minutes)), token);
    }

    /// <summary>The provider says that the page of the payment was paid.</summary>
    internal static async Task PayAsync(ApiFactory factory, Guid paymentId) =>
        await NotifyOkAsync(factory, FaultyPaymentGateway.Of(factory).NotifyCheckoutCompleted((await StoredAsync(factory, paymentId)).CheckoutId!));

    internal static async Task NotifyOkAsync(ApiFactory factory, SignedNotification notification)
    {
        using var stripe = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, Urls.Rel("/api/v1/webhooks/stripe"))
        {
            Content = new ByteArrayContent(notification.Payload.ToArray()),
        };
        request.Headers.TryAddWithoutValidation("Stripe-Signature", notification.SignatureHeader);
        using var response = await stripe.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>The state of the payment and the one its beers share.</summary>
    internal static async Task<(string Payment, string Beers)> StateAsync(ApiFactory factory, Guid paymentId)
    {
        await using var db = TestDb.Connect(factory.ConnectionString);
        var beers = await db.Organization.BeerEntries.AsNoTracking().Where(e => e.PaymentId == paymentId)
            .Select(e => e.Status).Distinct().ToListAsync(TestContext.Current.CancellationToken);
        return ((await StoredAsync(factory, paymentId)).Status.ToString(), Assert.Single(beers).ToString());
    }

    internal static async Task<string> OrganizerEmailAsync(ApiFactory factory, string accountId)
    {
        await using var db = TestDb.Connect(factory.ConnectionString);
        return await db.Organizers.Where(o => o.StripeAccountId == accountId).Select(o => o.Email).SingleAsync(TestContext.Current.CancellationToken);
    }

    internal static async Task<List<(string Action, string Actor, string Data)>> AuditAsync(ApiFactory factory, Guid entityId) =>
        await PaymentAccountApi.AuditAsync(factory, entityId);
}
