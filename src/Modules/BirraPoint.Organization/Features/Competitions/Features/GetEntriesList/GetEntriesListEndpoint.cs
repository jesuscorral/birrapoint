using BirraPoint.Common.Security;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Features.Competitions.Features.GetEntriesList;

internal static class GetEntriesListEndpoint
{
    internal static IEndpointRouteBuilder MapGetEntriesListEndpoint(this IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapGroup("/{competitionId:guid}/entries")
                .RequireAuthorization(Policies.Organizer)
                .WithTags("Entries")
                .MapGet("/", async (Guid competitionId, ISender sender, CancellationToken cancellationToken) =>
                {
                    var result = await sender.Send(new ListEntriesQuery(competitionId), cancellationToken);
                    return result is null ? Results.NotFound() : Results.Ok(result);
                })
                .WithName("ListEntries")
                .Produces<IReadOnlyList<EntryDto>>()
                .Produces(StatusCodes.Status404NotFound);
        return endpointsGroup;
    }
}
