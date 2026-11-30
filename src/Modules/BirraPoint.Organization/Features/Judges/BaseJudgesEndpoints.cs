using BirraPoint.Common.Security;
using BirraPoint.Organization.Features.Judges.Features.GetJudges;
using BirraPoint.Organization.Features.Judges.Features.NotifyJudges;
using BirraPoint.Organization.Features.Judges.Features.RegisterJudges;
using BirraPoint.Organization.Features.Judges.Features.ResendInvitation;
using BirraPoint.Organization.Features.Judges.Features.UpdateJudgeEmail;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Features.Judges;

/// <summary>Maps the Judges endpoints (contracts/rest-api.md §Judges) — ORGANIZER-only. The
/// judge roster import flow lives in Modules/Organization/Features/Import (BaseImportEndpoints).</summary>
internal static class BaseJudgesEndpoints
{
    public static IEndpointRouteBuilder MapJudgesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/competitions/{competitionId:guid}/judges")
            .RequireAuthorization(Policies.Organizer)
            .WithTags("Judges");

        group.MapRegisterJudgesEndpoint()
            .MapGetJudgesEndpoint()
            .MapUpdateJudgeEmailEndpoint()
            .MapResendInvitationEndpoint()
            .MapNotifyJudgesEndpoint();

        return endpoints;
    }
}
