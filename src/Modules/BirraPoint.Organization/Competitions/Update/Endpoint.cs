using BirraPoint.Organization.Competitions.Shared.Dtos;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Competitions.Update;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapPut("/{id:guid}", async (Guid id, Request command, ISender sender, CancellationToken cancellationToken) =>
        {
            var result = await sender.Send(command with { Id = id }, cancellationToken);
            return result is null ? Results.NotFound() : Results.Ok(result);
        })
        .WithName("UpdateCompetition")
        .Produces<CompetitionDetailDto>()
        .Produces(StatusCodes.Status404NotFound);
    }
}
