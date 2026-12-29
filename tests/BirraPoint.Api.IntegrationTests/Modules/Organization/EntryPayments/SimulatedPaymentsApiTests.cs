using System.Net;
using System.Text;
using BirraPoint.Api.IntegrationTests.Modules.Organization.Entries;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Host.Extensions;
using BuildingBlocks.Payments;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.EntryPayments.PaidEntriesApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.EntryPayments;

/// <summary>The endpoint that stands for the payment page while the provider is simulated.</summary>
public sealed class SimulatedPaymentsApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task ItOnlyHandsOverTheNotificationThatTheWebhookThenVerifies()
    {
        var (organizer, _) = await ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PublishPaidAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var payment = await RegisterPaidAsync(brewer, competition);
        var checkoutId = (await StoredAsync(factory, payment.Id)).CheckoutId!;
        using var anonymous = factory.CreateClient();

        using var response = await PostAsync(anonymous, checkoutId, "paid");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.Equal(("Pending", "PendingPayment"), await StateAsync(factory, payment.Id));

        await NotifyOkAsync(factory, new SignedNotification(
            Encoding.UTF8.GetBytes(body.GetProperty("payload").GetString()!), body.GetProperty("signature").GetString()!));
        Assert.Equal(("Paid", "Registered"), await StateAsync(factory, payment.Id));
    }

    [Theory]
    [InlineData("cs_unknown", "paid")]
    [InlineData("cs_unknown", "expired")]
    [InlineData("cs_unknown", "stolen")]
    public async Task AnUnknownPageOrOutcomeIsNotFound(string checkoutId, string outcome)
    {
        using var anonymous = factory.CreateClient();
        using var response = await PostAsync(anonymous, checkoutId, outcome);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ItDoesNotExistWithoutTheSimulatedProvider()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.Sources.Clear();
        builder.Services.AddPayments(builder.Configuration, isProduction: false);
        await using var app = builder.Build();

        app.MapSimulatedPayments();

        Assert.Empty(((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints));
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string checkoutId, string outcome) =>
        client.PostAsync(Urls.Rel($"/api/v1/simulated-payments/{checkoutId}/{outcome}"), null, TestContext.Current.CancellationToken);
}
