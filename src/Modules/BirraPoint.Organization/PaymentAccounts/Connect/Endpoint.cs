using BirraPoint.Common.Security;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.PaymentAccounts.Connect;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapPost("/onboarding", async (ISender sender, CancellationToken cancellationToken) =>
            Results.Ok(await sender.Send(new Request(), cancellationToken)))
        .RequireRateLimiting(Policies.PaymentAccountRateLimit)
        .WithName("ConnectPaymentAccount")
        .Produces<Response>()
        .Produces(StatusCodes.Status409Conflict)
        .Produces(StatusCodes.Status429TooManyRequests)
        .Produces(StatusCodes.Status503ServiceUnavailable);
    }
}
