using System.Net;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.Modules.Organization.Entries;
using BirraPoint.Api.IntegrationTests.TestHost;
using BuildingBlocks.Payments;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.EntryPayments.PaidEntriesApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.EntryPayments;

/// <summary>Reading, continuing and cancelling a payment (US70, US71, FR-302 to FR-307).</summary>
public sealed class FollowPaymentApiTests(ApiFactory factory) : IClassFixture<ApiFactory>, IDisposable
{
    private FaultyPaymentGateway Gateway => FaultyPaymentGateway.Of(factory);

    public void Dispose()
    {
        Gateway.Fault = null;
        Gateway.OnCheckoutClosed = null;
    }

    [Fact]
    public async Task APendingPaymentIsReadAndContinuedOnTheSamePage()
    {
        await using var scene = await SceneAsync(beers: 2);
        var before = await StoredAsync(factory, scene.Payment.Id);

        var payment = await PaymentAsync(scene.Brewer, scene.Payment.Id);
        using var continued = await PaidEntriesApi.PostAsync(scene.Brewer, scene.Payment.Id, "checkout");

        Assert.Equal(
            ["beers", "canContinue", "competitionName", "competitionSlug", "currency", "id", "payUntil", "pricePerBeerCents", "status", "totalCents"],
            Keys(payment));
        Assert.Equal("Pending", payment.GetProperty("status").GetString());
        Assert.Equal(1700, payment.GetProperty("totalCents").GetInt32());
        Assert.True(payment.GetProperty("canContinue").GetBoolean());
        Assert.Equal(["Cerveza 1", "Cerveza 2"], payment.GetProperty("beers").EnumerateArray().Select(b => b.GetProperty("beerName").GetString()));
        Assert.DoesNotContain(before.StripeAccountId, payment.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain(before.CheckoutId!, payment.GetRawText(), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.OK, continued.StatusCode);
        Assert.Equal(scene.Payment.CheckoutUrl, (await JsonAsync(continued)).GetProperty("checkoutUrl").GetString());
        var after = await StoredAsync(factory, scene.Payment.Id);
        Assert.Equal((before.PayUntil, before.ReservedUntil, before.CheckoutId), (after.PayUntil, after.ReservedUntil, after.CheckoutId));
        Assert.Single(Gateway.CheckoutRequests, r => r.ConnectedAccountId == before.StripeAccountId);
    }

    [Fact]
    public async Task MyBeersShowTheirPaymentUntilItExpires()
    {
        await using var scene = await SceneAsync();

        var pending = await MyBeersApi.MineAsync(scene.Brewer, scene.Payment.Beers[0]);
        await ElapseAsync(factory, scene.Payment.Id, 32);
        var closing = await MyBeersApi.MineAsync(scene.Brewer, scene.Payment.Beers[0]);
        await ElapseAsync(factory, scene.Payment.Id, 4);
        var expired = await MyBeersApi.MineAsync(scene.Brewer, scene.Payment.Beers[0]);

        Assert.Equal("PendingPayment", pending.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, pending.GetProperty("lockedReason").ValueKind);
        Assert.Equal(["canContinue", "id", "payUntil", "status"], Keys(pending.GetProperty("payment")));
        Assert.True(pending.GetProperty("payment").GetProperty("canContinue").GetBoolean());
        Assert.False(closing.GetProperty("payment").GetProperty("canContinue").GetBoolean());
        Assert.Equal(("Expired", "expired"), (expired.GetProperty("status").GetString(), expired.GetProperty("lockedReason").GetString()));
        Assert.Equal(JsonValueKind.Null, expired.GetProperty("payment").ValueKind);
    }

    [Fact]
    public async Task AnExpiredPaymentCannotBeContinued()
    {
        await using var scene = await SceneAsync();
        await ElapseAsync(factory, scene.Payment.Id, 36);

        var payment = await PaymentAsync(scene.Brewer, scene.Payment.Id);
        using var continued = await PaidEntriesApi.PostAsync(scene.Brewer, scene.Payment.Id, "checkout");
        using var cancelled = await PaidEntriesApi.PostAsync(scene.Brewer, scene.Payment.Id, "cancel");

        Assert.Equal(("Expired", false), (payment.GetProperty("status").GetString(), payment.GetProperty("canContinue").GetBoolean()));
        await AssertProblemAsync(continued, HttpStatusCode.Conflict, "payment-expired");
        Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
    }

    [Fact]
    public async Task CancellingClosesThePageAndFreesEveryPlace()
    {
        await using var scene = await SceneAsync(beers: 3, entryLimit: 3);
        var stored = await StoredAsync(factory, scene.Payment.Id);

        using var single = await MyBeersApi.WithdrawAsync(scene.Brewer, scene.Payment.Beers[0]);
        using var cancelled = await PaidEntriesApi.PostAsync(scene.Brewer, scene.Payment.Id, "cancel");
        using var again = await PaidEntriesApi.PostAsync(scene.Brewer, scene.Payment.Id, "cancel");
        using var continued = await PaidEntriesApi.PostAsync(scene.Brewer, scene.Payment.Id, "checkout");

        Assert.Equal("payment-pending", await MyBeersApi.AssertLockedAsync(single));
        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NoContent), (cancelled.StatusCode, again.StatusCode));
        var problem = await AssertProblemAsync(continued, HttpStatusCode.Conflict, "payment-not-pending");
        Assert.Equal("Cancelled", problem.GetProperty("status").GetString());
        Assert.Equal(
            CheckoutState.Expired,
            await Gateway.GetCheckoutStateAsync(stored.StripeAccountId, stored.CheckoutId!, TestContext.Current.CancellationToken));
        foreach (var beer in scene.Payment.Beers)
        {
            Assert.Equal("Withdrawn", (await MyBeersApi.StoredAsync(factory, beer)).Status);
        }

        Assert.Equal(["EntryPaymentCreated", "EntryPaymentCancelled"], (await AuditAsync(factory, scene.Payment.Id)).Select(a => a.Action));
        await RegisterPaidAsync(scene.Brewer, scene.Competition, beers: 3);
    }

    /// <summary>Closing the page makes the provider notify it, and that can arrive before the cancellation ends (FR-303).</summary>
    [Fact]
    public async Task ACancellationIsKeptWhenTheNotificationOfItsOwnPageArrivesFirst()
    {
        await using var scene = await SceneAsync(beers: 2);
        Gateway.OnCheckoutClosed = checkoutId => NotifyOkAsync(factory, Gateway.NotifyCheckoutExpired(checkoutId));

        using var cancelled = await PaidEntriesApi.PostAsync(scene.Brewer, scene.Payment.Id, "cancel");

        Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
        Assert.Equal(("Cancelled", "Withdrawn"), await StateAsync(factory, scene.Payment.Id));
        Assert.Equal(
            ["EntryPaymentCreated", "EntryPaymentExpired", "EntryPaymentCancelled"],
            (await AuditAsync(factory, scene.Payment.Id)).Select(a => a.Action));
    }

    [Fact]
    public async Task APaymentMadeMeanwhileCannotBeCancelled()
    {
        await using var scene = await SceneAsync();
        var stored = await StoredAsync(factory, scene.Payment.Id);
        Gateway.NotifyCheckoutCompleted(stored.CheckoutId!);

        // Only the provider knows yet.
        using var early = await PaidEntriesApi.PostAsync(scene.Brewer, scene.Payment.Id, "cancel");
        Assert.Equal("PendingPayment", (await MyBeersApi.StoredAsync(factory, scene.Payment.Beers[0])).Status);
        await PayAsync(factory, scene.Payment.Id);
        using var late = await PaidEntriesApi.PostAsync(scene.Brewer, scene.Payment.Id, "cancel");

        foreach (var response in new[] { early, late })
        {
            var problem = await AssertProblemAsync(response, HttpStatusCode.Conflict, "payment-not-pending");
            Assert.Equal("Paid", problem.GetProperty("status").GetString());
        }

        Assert.Equal("Paid", (await PaymentAsync(scene.Brewer, scene.Payment.Id)).GetProperty("status").GetString());
        Assert.Equal("Registered", (await MyBeersApi.StoredAsync(factory, scene.Payment.Beers[0])).Status);
    }

    [Fact]
    public async Task IfTheProviderDoesNotAnswerNothingIsCancelled()
    {
        await using var scene = await SceneAsync();
        Gateway.Fault = PaymentError.ProviderUnavailable;

        using var failed = await PaidEntriesApi.PostAsync(scene.Brewer, scene.Payment.Id, "cancel");
        Gateway.Fault = null;

        await AssertProblemAsync(failed, HttpStatusCode.ServiceUnavailable, "payments-unavailable");
        Assert.Equal("Pending", (await PaymentAsync(scene.Brewer, scene.Payment.Id)).GetProperty("status").GetString());
        using var retried = await PaidEntriesApi.PostAsync(scene.Brewer, scene.Payment.Id, "cancel");
        Assert.Equal(HttpStatusCode.NoContent, retried.StatusCode);
    }

    [Fact]
    public async Task APendingBeerCanBeCorrected()
    {
        await using var scene = await SceneAsync();

        using var edited = await MyBeersApi.PutAsync(scene.Brewer, scene.Payment.Beers[0], MyBeersApi.Change(scene.Competition, 0));

        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        Assert.Equal("PendingPayment", (await JsonAsync(edited)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task ThePaymentOfAnotherBrewerDoesNotExist()
    {
        await using var scene = await SceneAsync();
        using var other = ClientFor(factory, NewAccount());

        foreach (var id in new[] { scene.Payment.Id, Guid.NewGuid() })
        {
            using var read = await other.GetAsync(Urls.Rel($"{PaymentsPath}/{id}"), TestContext.Current.CancellationToken);
            using var continued = await PaidEntriesApi.PostAsync(other, id, "checkout");
            using var cancelled = await PaidEntriesApi.PostAsync(other, id, "cancel");
            Assert.All([read, continued, cancelled], r => Assert.Equal(HttpStatusCode.NotFound, r.StatusCode));
        }

        using var judge = ClientFor(factory, NewAccount(), "JUDGE", "ORGANIZER");
        using var forbidden = await PaidEntriesApi.PostAsync(judge, scene.Payment.Id, "checkout");
        using var anonymous = factory.CreateClient();
        using var unauthorized = await PaidEntriesApi.PostAsync(anonymous, scene.Payment.Id, "cancel");
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized), (forbidden.StatusCode, unauthorized.StatusCode));
        Assert.Equal("Pending", (await PaymentAsync(scene.Brewer, scene.Payment.Id)).GetProperty("status").GetString());
    }

    private async Task<Scene> SceneAsync(int beers = 1, int? entryLimit = null)
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer, entryLimit);
        var brewer = ClientFor(factory, NewAccount());
        return new Scene(brewer, competition, await RegisterPaidAsync(brewer, competition, beers));
    }

    /// <summary>A brewer with one pending payment.</summary>
    private sealed record Scene(HttpClient Brewer, Competition Competition, (Guid Id, List<Guid> Beers, string CheckoutUrl) Payment)
        : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            Brewer.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
