using BirraPoint.Organization.JudgeApplications.Shared;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.JudgeApplications.Submit;

internal static class Endpoint
{
    internal sealed record Body(
        string? BjcpRank, string? BjcpId, string? PreferredCategory, string? Preferences, AllergiesBody? Allergies);

    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapPost("/judge-applications", async (string slug, Body body, ISender sender, CancellationToken cancellationToken) =>
        {
            var result = await sender.Send(
                new Request(slug, body.BjcpRank, body.BjcpId, body.PreferredCategory, body.Preferences, body.Allergies),
                cancellationToken);
            return result is null ? Results.NotFound() : Results.Created("/api/v1/me/judge-applications", result);
        })
        .WithName("SubmitJudgeApplication")
        .Produces<Response>(StatusCodes.Status201Created)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);
    }
}
