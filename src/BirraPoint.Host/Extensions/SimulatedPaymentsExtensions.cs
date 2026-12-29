using System.Text;
using BuildingBlocks.Payments;

namespace BirraPoint.Host.Extensions;

/// <summary>Stands for the payment page while the provider is simulated, so that a payment can be made in local and
/// automated tests. It returns the signed notification that the provider would send and changes nothing itself: the caller
/// posts it to the webhook, which verifies it. Never mapped with a real provider, and production refuses the simulated one
/// at startup (FR-212).</summary>
internal static class SimulatedPaymentsExtensions
{
    private sealed record SimulatedNotification(string Payload, string Signature);

    public static void MapSimulatedPayments(this WebApplication app)
    {
        if (app.Services.GetService<IPaymentSimulator>() is not { } simulator)
        {
            return;
        }

        app.MapPost("/api/v1/simulated-payments/{checkoutId}/{outcome}", (string checkoutId, string outcome) =>
        {
            try
            {
                SignedNotification? notification = outcome switch
                {
                    "paid" => simulator.NotifyCheckoutCompleted(checkoutId),
                    "expired" => simulator.NotifyCheckoutExpired(checkoutId),
                    _ => null,
                };
                return notification is null
                    ? Results.NotFound()
                    : Results.Ok(new SimulatedNotification(Encoding.UTF8.GetString(notification.Payload.Span), notification.SignatureHeader));
            }
            catch (PaymentException)
            {
                return Results.NotFound();
            }
        })
        .AllowAnonymous()
        .ExcludeFromDescription();
    }
}
