using BirraPoint.Organization.Competitions.Shared.Dtos;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Competitions.SetCategories;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapPut("/{id:guid}/categories", async (Guid id, Request command, ISender sender, CancellationToken cancellationToken) =>
        {
            var result = await sender.Send(command with { CompetitionId = id }, cancellationToken);
            return result is null ? Results.NotFound() : Results.Ok(result);
        })
        .WithName("SetCompetitionCategories")
        .Produces<CompetitionCategoriesDto>()
        .Produces(StatusCodes.Status404NotFound);
    }
}
