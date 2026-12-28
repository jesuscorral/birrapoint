using System.Net;
using System.Text;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.Modules.Organization.Entries;
using BirraPoint.Api.IntegrationTests.Modules.Organization.PaymentNotifications;
using BirraPoint.Api.IntegrationTests.TestHost;
using BuildingBlocks.Payments;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.EntryPayments.PaidEntriesApi;
using Applications = BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications.JudgeApplicationsApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.EntryPayments;

/// <summary>A payment made in time registers its beers, once (US72, FR-309 to FR-314).</summary>
public sealed class ConfirmPaymentApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private FaultyPaymentGateway Gateway => FaultyPaymentGateway.Of(factory);

    [Fact]
    public async Task APaidPageRegistersEveryBeerAndTellsTheBrewerOnce()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        var account = NewAccount();
        using var brewer = ClientFor(factory, account);
        var payment = await RegisterPaidAsync(brewer, competition, beers: 2);
        await AssertEmailCountAsync(factory, account.Email, 0);
        var paid = Gateway.NotifyCheckoutCompleted((await StoredAsync(factory, payment.Id)).CheckoutId!);

        await NotifyOkAsync(factory, paid);
        await NotifyOkAsync(factory, paid);

        Assert.Equal(("Paid", "Registered"), await StateAsync(factory, payment.Id));
        var stored = await StoredAsync(factory, payment.Id);
        Assert.StartsWith("pi_sim_", stored.PaymentIntentId, StringComparison.Ordinal);
        Assert.NotNull(stored.ConfirmedAt);
        await AssertEmailCountAsync(factory, account.Email, 1);
        var email = Assert.Single(Emails(factory).Sent, e => e.ToEmail == account.Email);
        Assert.Contains("Cerveza 1", email.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("Cerveza 2", email.HtmlBody, StringComparison.Ordinal);

        var listed = await GetJsonAsync(organizer, $"/api/v1/competitions/{competition.Id}/entries");
        Assert.Equal(2, listed.GetArrayLength());
        var seen = await PaymentAsync(brewer, payment.Id);
        Assert.Equal("Paid", seen.GetProperty("status").GetString());
        Assert.DoesNotContain(stored.PaymentIntentId!, seen.GetRawText(), StringComparison.Ordinal);
        var beer = await MyBeersApi.MineAsync(brewer, payment.Beers[0]);
        Assert.Equal(("Registered", "Paid"), (beer.GetProperty("status").GetString(), beer.GetProperty("payment").GetProperty("status").GetString()));

        var audit = Assert.Single(await AuditAsync(factory, payment.Id), a => a.Action == "EntryPaymentConfirmed");
        Assert.Equal("stripe-webhook", audit.Actor);
        Assert.DoesNotContain(account.Email, audit.Data, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ManyDeliveriesAtOnceTakeEffectOnce()
    {
        var (organizer, accountId) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        var account = NewAccount();
        using var brewer = ClientFor(factory, account);
        var payment = await RegisterPaidAsync(brewer, competition, beers: 2);
        var checkoutId = (await StoredAsync(factory, payment.Id)).CheckoutId!;

        // Half are the same event and half are others that say the same.
        var same = Completed("evt_" + checkoutId, accountId, checkoutId);
        await Task.WhenAll(Enumerable.Range(0, 20).Select(i =>
            NotifyOkAsync(factory, i % 2 == 0 ? same : Completed($"evt_{i}_{checkoutId}", accountId, checkoutId))));

        Assert.Equal(("Paid", "Registered"), await StateAsync(factory, payment.Id));
        Assert.Single(await AuditAsync(factory, payment.Id), a => a.Action == "EntryPaymentConfirmed");
        await AssertEmailCountAsync(factory, account.Email, 1);
    }

    [Theory]
    [InlineData("account")]
    [InlineData("amount")]
    [InlineData("currency")]
    [InlineData("page")]
    [InlineData("money")]
    public async Task ANotificationThatDoesNotMatchConfirmsNothing(string wrong)
    {
        var (organizer, accountId) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var payment = await RegisterPaidAsync(brewer, competition, beers: 2);
        var checkoutId = (await StoredAsync(factory, payment.Id)).CheckoutId!;
        using var logs = CapturedLogs.Of(factory);

        await NotifyOkAsync(factory, Completed(
            $"evt_wrong_{Guid.NewGuid():N}",
            wrong == "account" ? "acct_other" : accountId,
            wrong == "page" ? "cs_other" : checkoutId,
            wrong == "amount" ? 1699 : 1700,
            wrong == "currency" ? "usd" : "eur",
            wrong == "money" ? "unpaid" : "paid"));

        Assert.Equal(("Pending", "PendingPayment"), await StateAsync(factory, payment.Id));
        Assert.Equal(
            wrong is "account" or "amount" or "currency",
            logs.Text.Contains($"does not match payment {payment.Id}: {wrong}", StringComparison.Ordinal));
        Assert.All(
            [accountId, "acct_other", checkoutId, "1699"],
            sensitive => Assert.DoesNotContain(sensitive, logs.Text, StringComparison.Ordinal));

        // The right one still counts.
        await PayAsync(factory, payment.Id);
        Assert.Equal(("Paid", "Registered"), await StateAsync(factory, payment.Id));
    }

    [Fact]
    public async Task APaidBeerOfAnAcceptedJudgeIsNotValidForBestOfShow()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        var judge = NewAccount("judge");
        await SeedAcceptedJudgeAsync(competition.Id, judge);
        using var brewer = ClientFor(factory, judge);
        var payment = await RegisterPaidAsync(brewer, competition);

        await PayAsync(factory, payment.Id);

        Assert.True(await Applications.NotValidForBosAsync(factory, payment.Beers[0]));
    }

    private static SignedNotification Completed(
        string eventId, string accountId, string checkoutId, long amount = 1700, string currency = "eur", string status = "paid")
    {
        var body = JsonSerializer.Serialize(new
        {
            id = eventId,
            type = "checkout.session.completed",
            account = accountId,
            data = new { @object = new { id = checkoutId, payment_status = status, amount_total = amount, currency, payment_intent = "pi_test" } },
        });
        return new SignedNotification(Encoding.UTF8.GetBytes(body), StripeWebhookApiTests.Sign(body, "whsec_simulated"));
    }

    private async Task SeedAcceptedJudgeAsync(Guid competitionId, Account judge)
    {
        await using var db = TestDb.Connect(factory.ConnectionString);
        db.Judges.Add(new BirraPoint.Organization.Domain.Judge
        {
            CompetitionId = competitionId,
            DisplayName = "Juez",
            Email = judge.Email,
            KeycloakUserId = judge.Sub,
        });
        await db.Organization.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
}
