using System.Net;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.Modules.Organization.Entries;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Organization.EntryPayments.Jobs;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.EntryPayments.PaidEntriesApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.EntryPayments;

/// <summary>What is never paid releases its places (US73, FR-315, FR-316).</summary>
public sealed class ExpirePaymentApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private FaultyPaymentGateway Gateway => FaultyPaymentGateway.Of(factory);

    [Fact]
    public async Task AnExpiredPageReleasesItsPlacesAtOnce()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer, entryLimit: 2);
        using var brewer = ClientFor(factory, NewAccount());
        var payment = await RegisterPaidAsync(brewer, competition, beers: 2);

        await NotifyOkAsync(factory, Gateway.NotifyCheckoutExpired((await StoredAsync(factory, payment.Id)).CheckoutId!));

        Assert.Equal(("Expired", "Expired"), await StateAsync(factory, payment.Id));
        Assert.Single(await AuditAsync(factory, payment.Id), a => a is { Action: "EntryPaymentExpired", Actor: "stripe-webhook" });
        await RegisterPaidAsync(brewer, competition, beers: 2);
    }

    [Fact]
    public async Task WithoutANotificationTheSystemExpiresItWhenItsTimeEnds()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var payment = await RegisterPaidAsync(brewer, competition);
        var reservedUntil = (await StoredAsync(factory, payment.Id)).ReservedUntil;

        // The registration itself left the message for the end of the reservation.
        await EventualAssert.OutboxDrainedAsync(factory.ConnectionString);
        Assert.Equal(1, await DueAtAsync(payment.Id, reservedUntil));

        // One that arrives early is sent again for the time left.
        await PublishExpiryAsync(payment.Id);
        await EventualAssert.EqualAsync(2, () => DueAtAsync(payment.Id, reservedUntil), "the early message was sent again");
        Assert.Equal(("Pending", "PendingPayment"), await StateAsync(factory, payment.Id));

        await ElapseAsync(factory, payment.Id, 36);
        await PublishExpiryAsync(payment.Id);
        await EventualAssert.EqualAsync(("Expired", "Expired"), () => StateAsync(factory, payment.Id), "the payment expired");
        Assert.Single(await AuditAsync(factory, payment.Id), a => a is { Action: "EntryPaymentExpired", Actor: "payment-expiry" });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnEndedPaymentDoesNotExpire(bool paid)
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var payment = await RegisterPaidAsync(brewer, competition);
        if (paid)
        {
            await PayAsync(factory, payment.Id);
        }
        else
        {
            using var cancelled = await PaidEntriesApi.PostAsync(brewer, payment.Id, "cancel");
            Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
            // Closing the page makes the provider notify it too.
            await NotifyOkAsync(factory, Gateway.NotifyCheckoutExpired((await StoredAsync(factory, payment.Id)).CheckoutId!));
        }

        var before = await StateAsync(factory, payment.Id);
        await ElapseAsync(factory, payment.Id, 36);
        await PublishExpiryAsync(payment.Id);
        await EventualAssert.OutboxDrainedAsync(factory.ConnectionString);

        Assert.Equal(paid ? ("Paid", "Registered") : ("Cancelled", "Withdrawn"), before);
        Assert.Equal(before, await StateAsync(factory, payment.Id));
    }

    [Fact]
    public async Task AFormWhosePageNeverOpenedStartsAgainAfterExpiring()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var body = await PaidFormAsync(brewer, competition);
        using var first = await EntriesApi.PostAsync(brewer, competition.Slug, body);
        var id = (await JsonAsync(first)).GetProperty("payment").GetProperty("id").GetGuid();
        await using (var db = TestDb.Connect(factory.ConnectionString))
        {
            await db.Organization.EntryPayments.Where(p => p.Id == id).ExecuteUpdateAsync(
                set => set.SetProperty(p => p.CheckoutId, (string?)null).SetProperty(p => p.CheckoutUrl, (string?)null),
                TestContext.Current.CancellationToken);
        }

        await ElapseAsync(factory, id, 36);
        await PublishExpiryAsync(id);
        await EventualAssert.EqualAsync(("Expired", "Expired"), () => StateAsync(factory, id), "the payment expired");

        using var again = await EntriesApi.PostAsync(brewer, competition.Slug, body);
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
        Assert.NotEqual(id, (await JsonAsync(again)).GetProperty("payment").GetProperty("id").GetGuid());
    }

    private Task PublishExpiryAsync(Guid paymentId) =>
        factory.Services.GetRequiredService<IBus>().Publish(new ExpireEntryPayment(paymentId), TestContext.Current.CancellationToken);

    /// <summary>How many messages of the payment the transport will hand over at that time.</summary>
    private async Task<int> DueAtAsync(Guid paymentId, DateTimeOffset time)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM transport.message_delivery d JOIN transport.message m USING (transport_message_id) " +
            "JOIN transport.queue q ON q.id = d.queue_id WHERE q.type = 1 AND m.body::text LIKE @id " +
            "AND d.enqueue_time BETWEEN @from AND @to",
            connection);
        command.Parameters.AddWithValue("id", $"%{paymentId}%");
        command.Parameters.AddWithValue("from", time.AddSeconds(-1));
        command.Parameters.AddWithValue("to", time.AddSeconds(30));
        return (int)(long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }
}
