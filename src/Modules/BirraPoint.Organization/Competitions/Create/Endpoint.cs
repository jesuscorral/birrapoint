using BirraPoint.Organization.Competitions.Shared.Dtos;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Competitions.Create;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapPost("/", async (Request command, ISender sender, CancellationToken cancellationToken) =>
        {
            var result = await sender.Send(command, cancellationToken);
            return Results.Created($"/api/v1/competitions/{result.Id}", result);
        })
        .WithName("CreateCompetition")
        .Produces<CompetitionDetailDto>(StatusCodes.Status201Created);
    }
}
