using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Entries.ExportRegistrations;

internal static class Endpoint
{
    private const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapGet("/export", async (Guid competitionId, ISender sender, CancellationToken cancellationToken) =>
            await sender.Send(new Request(competitionId), cancellationToken) is { } file
                ? Results.File(file, ContentType, "inscripciones.xlsx")
                : Results.NotFound())
        .WithName("ExportRegistrations")
        .Produces(StatusCodes.Status200OK, contentType: ContentType)
        .Produces(StatusCodes.Status404NotFound);
    }
}
