using BirraPoint.Common.Security;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.PaymentAccounts.Refresh;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapPost("/refresh", async (ISender sender, CancellationToken cancellationToken) =>
            Results.Ok(await sender.Send(new Request(), cancellationToken)))
        .RequireRateLimiting(Policies.PaymentAccountRateLimit)
        .WithName("RefreshPaymentAccount")
        .Produces<Response>()
        .Produces(StatusCodes.Status429TooManyRequests);
    }
}
