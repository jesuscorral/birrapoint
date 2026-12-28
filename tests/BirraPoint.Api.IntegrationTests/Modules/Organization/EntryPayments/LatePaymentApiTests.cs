using System.Net;
using System.Net.Http.Json;
using BirraPoint.Api.IntegrationTests.Modules.Organization.Entries;
using BirraPoint.Api.IntegrationTests.TestHost;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.EntryPayments.PaidEntriesApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.EntryPayments;

/// <summary>A confirmation that arrives when the places are free again (US74, FR-317 to FR-320).</summary>
public sealed class LatePaymentApiTests(ApiFactory factory) : IClassFixture<ApiFactory>, IDisposable
{
    private static readonly string[] DarkStyles = ["20C"];

    private FaultyPaymentGateway Gateway => FaultyPaymentGateway.Of(factory);

    public void Dispose() => Gateway.OnCheckoutRequested = null;

    [Fact]
    public async Task ALatePaymentRegistersItsBeersIfThereIsRoom()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer, entryLimit: 2);
        var account = NewAccount();
        using var brewer = ClientFor(factory, account);
        var payment = await RegisterPaidAsync(brewer, competition, beers: 2);
        await ElapseAsync(factory, payment.Id, 36);

        await PayAsync(factory, payment.Id);

        Assert.Equal(("Paid", "Registered"), await StateAsync(factory, payment.Id));
        await AssertEmailCountAsync(factory, account.Email, 1);
    }

    [Fact]
    public async Task WithoutRoomNothingIsRegisteredAndBothSidesAreToldOnce()
    {
        var (organizer, accountId) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer, entryLimit: 2);
        var account = NewAccount();
        using var brewer = ClientFor(factory, account);
        using var other = ClientFor(factory, NewAccount());
        var payment = await RegisterPaidAsync(brewer, competition, beers: 2);
        await ElapseAsync(factory, payment.Id, 36);
        await RegisterPaidAsync(other, competition);

        await PayAsync(factory, payment.Id);
        await PayAsync(factory, payment.Id);

        Assert.Equal(("RefundDue", "Expired"), await StateAsync(factory, payment.Id));
        var organizerEmail = await OrganizerEmailAsync(factory, accountId);
        await AssertEmailCountAsync(factory, organizerEmail, 1);
        await AssertEmailCountAsync(factory, account.Email, 1);

        var stored = await StoredAsync(factory, payment.Id);
        var toOrganizer = Assert.Single(Emails(factory).Sent, e => e.ToEmail == organizerEmail);
        var toBrewer = Assert.Single(Emails(factory).Sent, e => e.ToEmail == account.Email);
        Assert.All(
            [competition.Name, account.Email, "Ana Gomez", "Cerveza 1", "Cerveza 2", "17,00 €", stored.PaymentIntentId!],
            expected => Assert.Contains(expected, toOrganizer.HtmlBody, StringComparison.Ordinal));
        Assert.All(
            [competition.Name, "Cerveza 1", "17,00 €"],
            expected => Assert.Contains(expected, toBrewer.HtmlBody, StringComparison.Ordinal));
        Assert.DoesNotContain(stored.PaymentIntentId!, toBrewer.HtmlBody, StringComparison.Ordinal);
        Assert.All(await EntriesAsync(factory, competition.Id), e =>
        {
            Assert.DoesNotContain(e.BlindCode, toOrganizer.HtmlBody, StringComparison.Ordinal);
            Assert.DoesNotContain(e.BlindCode, toBrewer.HtmlBody, StringComparison.Ordinal);
        });

        Assert.Equal("RefundDue", (await PaymentAsync(brewer, payment.Id)).GetProperty("status").GetString());
        var beer = await MyBeersApi.MineAsync(brewer, payment.Beers[0]);
        Assert.Equal(("Expired", "RefundDue"), (beer.GetProperty("status").GetString(), beer.GetProperty("payment").GetProperty("status").GetString()));
        Assert.Single(await AuditAsync(factory, payment.Id), a => a is { Action: "EntryPaymentRefundDue", Actor: "stripe-webhook" });

        foreach (var action in new[] { "checkout", "cancel" })
        {
            using var response = await PaidEntriesApi.PostAsync(brewer, payment.Id, action);
            var problem = await AssertProblemAsync(response, HttpStatusCode.Conflict, "payment-not-pending");
            Assert.Equal("RefundDue", problem.GetProperty("status").GetString());
        }
    }

    [Fact]
    public async Task TheTenBeersOfTheBrewerCountForALatePayment()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var late = await RegisterPaidAsync(brewer, competition, beers: 3);
        await ElapseAsync(factory, late.Id, 36);
        await RegisterPaidAsync(brewer, competition, beers: 8);

        await PayAsync(factory, late.Id);

        Assert.Equal(("RefundDue", "Expired"), await StateAsync(factory, late.Id));
    }

    [Fact]
    public async Task ALatePaymentWhoseCategoryIsGoneIsReturned()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var payment = await RegisterPaidAsync(brewer, competition);
        await ElapseAsync(factory, payment.Id, 36);
        using var changed = await organizer.PutAsJsonAsync(
            $"/api/v1/competitions/{competition.Id}/categories",
            new { categories = new[] { new { name = "Oscuras", displayOrder = 0, styleCodes = DarkStyles } } },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

        await PayAsync(factory, payment.Id);

        Assert.Equal(("RefundDue", "Expired"), await StateAsync(factory, payment.Id));
    }

    [Fact]
    public async Task OnceTheEvaluationStartedThePaymentIsReturnedEvenInTime()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var payment = await RegisterPaidAsync(brewer, competition);
        using var started = await PublishableCompetition.TransitionStateAsync(organizer, competition.Id, "InEvaluation");
        Assert.Equal(HttpStatusCode.OK, started.StatusCode);

        await PayAsync(factory, payment.Id);

        Assert.Equal(("RefundDue", "Expired"), await StateAsync(factory, payment.Id));
    }

    [Fact]
    public async Task ACancelledPaymentThatWasChargedIsNeverRevived()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var payment = await RegisterPaidAsync(brewer, competition);
        await using (var db = TestDb.Connect(factory.ConnectionString))
        {
            var stored = await db.Organization.EntryPayments.FindAsync([payment.Id], TestContext.Current.CancellationToken);
            Assert.True(stored!.Cancel());
            (await db.BeerEntries.FindAsync([payment.Beers[0]], TestContext.Current.CancellationToken))!.Withdraw();
            await db.Organization.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await PayAsync(factory, payment.Id);

        Assert.Equal(("RefundDue", "Withdrawn"), await StateAsync(factory, payment.Id));
    }

    [Fact]
    public async Task LatePaymentsForTheLastPlacesNeverOversell()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer, entryLimit: 6);
        var late = new List<Guid>();
        for (var i = 0; i < 6; i++)
        {
            using var brewer = ClientFor(factory, NewAccount());
            var payment = await RegisterPaidAsync(brewer, competition);
            late.Add(payment.Id);
        }

        foreach (var id in late)
        {
            await ElapseAsync(factory, id, 36);
        }

        using var other = ClientFor(factory, NewAccount());
        await RegisterPaidAsync(other, competition, beers: 4);

        await Task.WhenAll(late.Select(id => PayAsync(factory, id)));

        var states = new List<(string, string)>();
        foreach (var id in late)
        {
            states.Add(await StateAsync(factory, id));
        }

        Assert.Equal(2, states.Count(s => s == ("Paid", "Registered")));
        Assert.Equal(4, states.Count(s => s == ("RefundDue", "Expired")));
    }
}
