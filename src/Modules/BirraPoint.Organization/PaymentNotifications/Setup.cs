using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.PaymentNotifications;

/// <summary>Maps the webhook Stripe calls (contracts/rest-api.md §Payment notifications). Anonymous because Stripe has no
/// session: each notification carries a signature that is verified before anything else (FR-283). No limit per client:
/// Stripe sends its bursts from few addresses.</summary>
internal static class Setup
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/webhooks")
            .AllowAnonymous()
            .WithTags("Payment notifications");

        Receive.Endpoint.Map(group);
    }
}
