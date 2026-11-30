using BirraPoint.Common.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Judges;

/// <summary>Maps the Judges endpoints (contracts/rest-api.md §Judges): ORGANIZER-only. The judge roster import flow
/// lives in the Import area.</summary>
internal static class Setup
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/competitions/{competitionId:guid}/judges")
            .RequireAuthorization(Policies.Organizer)
            .WithTags("Judges");

        Register.Endpoint.Map(group);
        List.Endpoint.Map(group);
        UpdateEmail.Endpoint.Map(group);
        ResendInvitation.Endpoint.Map(group);
        Notify.Endpoint.Map(group);
    }
}
