using BirraPoint.Common.Security;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Accounts.GrantRole;

internal static class Endpoint
{
    internal sealed record Body(string? Role);

    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapPost("/roles", async (Body request, ISender sender, CancellationToken cancellationToken) =>
        {
            await sender.Send(new Request(request.Role), cancellationToken);
            return Results.NoContent();
        })
        .RequireRateLimiting(Policies.GrantRoleRateLimit)
        .WithName("GrantOwnRole")
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status429TooManyRequests);
    }
}
