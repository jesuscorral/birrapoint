using BirraPoint.Common.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.JudgeApplications;

/// <summary>Maps the judge applications (contracts/rest-api.md §Judge applications): the judge applies and follows their
/// own, the organizer decides on those of their competitions.</summary>
internal static class Setup
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var publicPage = endpoints.MapGroup("/api/v1/competitions/by-slug/{slug}")
            .RequireAuthorization(Policies.Judge)
            .WithTags("Judge applications");
        GetForm.Endpoint.Map(publicPage);
        Submit.Endpoint.Map(publicPage);

        var mine = endpoints.MapGroup("/api/v1/me/judge-applications")
            .RequireAuthorization(Policies.Judge)
            .WithTags("Judge applications");
        ListMine.Endpoint.Map(mine);
        Withdraw.Endpoint.Map(mine);
        SetAllergies.Endpoint.Map(mine);

        var organizer = endpoints.MapGroup("/api/v1/competitions/{competitionId:guid}/judge-applications")
            .RequireAuthorization(Policies.Organizer)
            .WithTags("Judge applications");
        List.Endpoint.Map(organizer);
        Decide.Endpoint.Map(organizer);
    }
}
