using BirraPoint.Common.Security;
using BirraPoint.Organization.Features.Import.Features.ConsolidateBeerImport;
using BirraPoint.Organization.Features.Import.Features.ConsolidateJudgeImport;
using BirraPoint.Organization.Features.Import.Features.EditBeerImportRow;
using BirraPoint.Organization.Features.Import.Features.EditJudgeImportRow;
using BirraPoint.Organization.Features.Import.Features.ExcludeBeerImportRow;
using BirraPoint.Organization.Features.Import.Features.ExcludeJudgeImportRow;
using BirraPoint.Organization.Features.Import.Features.GetBeerImport;
using BirraPoint.Organization.Features.Import.Features.GetJudgeImport;
using BirraPoint.Organization.Features.Import.Features.RevalidateBeerImport;
using BirraPoint.Organization.Features.Import.Features.UploadBeerImport;
using BirraPoint.Organization.Features.Import.Features.UploadJudgeImport;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Features.Import;

/// <summary>Maps every import endpoint — beer entries (contracts/rest-api.md §Beer Entry Import)
/// and the judge roster (§Judge Roster Import, US14) — ORGANIZER-only.</summary>
internal static class BaseImportEndpoints
{
    public static IEndpointRouteBuilder MapImportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var beerGroup = endpoints.MapGroup("/api/v1/competitions/{competitionId:guid}/imports/beers")
            .RequireAuthorization(Policies.Organizer)
            .WithTags("BeerImport");

        beerGroup.MapUploadBeerImportEndpoint()
            .MapGetBeerImportEndpoint()
            .MapRevalidateBeerImportEndpoint()
            .MapEditBeerImportRowEndpoint()
            .MapExcludeBeerImportRowEndpoint()
            .MapConsolidateBeerImportEndpoint();

        var judgeGroup = endpoints.MapGroup("/api/v1/competitions/{competitionId:guid}/imports/judges")
            .RequireAuthorization(Policies.Organizer)
            .WithTags("JudgeImport");

        judgeGroup.MapUploadJudgeImportEndpoint()
            .MapGetJudgeImportEndpoint()
            .MapEditJudgeImportRowEndpoint()
            .MapExcludeJudgeImportRowEndpoint()
            .MapConsolidateJudgeImportEndpoint();

        return endpoints;
    }
}
