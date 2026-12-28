using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.PaymentNotifications.Receive;

internal static class Endpoint
{
    private const int MaxBodyBytes = 256 * 1024;

    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        // The signature covers the exact bytes, so the body is never bound to a model.
        endpointsGroup.MapPost("/stripe", async (HttpRequest http, ISender sender, CancellationToken cancellationToken) =>
        {
            if (await ReadBodyAsync(http, cancellationToken) is not { } body)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            await sender.Send(new Request(body, http.Headers["Stripe-Signature"].ToString()), cancellationToken);
            return Results.Ok();
        })
        .WithName("ReceiveStripeNotification")
        .Produces(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status413PayloadTooLarge)
        .Produces(StatusCodes.Status503ServiceUnavailable);
    }

    /// <summary>Null when the body is over the limit, whatever its declared length says.</summary>
    private static async Task<byte[]?> ReadBodyAsync(HttpRequest http, CancellationToken cancellationToken)
    {
        if (http.ContentLength > MaxBodyBytes)
        {
            return null;
        }

        using var body = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await http.Body.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (body.Length + read > MaxBodyBytes)
            {
                return null;
            }

            await body.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        return body.ToArray();
    }
}
