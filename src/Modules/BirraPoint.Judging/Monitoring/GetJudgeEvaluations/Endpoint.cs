using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Judging.Monitoring.GetJudgeEvaluations;

internal static class Endpoint
{
    internal static void Map(IEndpointRouteBuilder endpointsGroup)
    {
        endpointsGroup.MapGet("/tables/{tableId:guid}/judges/{judgeId:guid}/evaluations", async (
            Guid competitionId, Guid tableId, Guid judgeId, ISender sender, CancellationToken cancellationToken) =>
        {
            var result = await sender.Send(new Request(competitionId, tableId, judgeId), cancellationToken);
            return result is null ? Results.NotFound() : Results.Ok(result);
        })
        .WithName("GetJudgeEvaluations")
        .Produces<Response>()
        .Produces(StatusCodes.Status404NotFound);
    }
}
