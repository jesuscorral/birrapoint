using BirraPoint.Common.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Import;

/// <summary>Maps every import endpoint: beer entries (contracts/rest-api.md §Beer Entry Import) and the judge roster
/// (§Judge Roster Import, US14), ORGANIZER-only.</summary>
internal static class Setup
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var beerGroup = endpoints.MapGroup("/api/v1/competitions/{competitionId:guid}/imports/beers")
            .RequireAuthorization(Policies.Organizer)
            .WithTags("BeerImport");

        UploadBeers.Endpoint.Map(beerGroup);
        GetBeers.Endpoint.Map(beerGroup);
        RevalidateBeers.Endpoint.Map(beerGroup);
        EditBeerRow.Endpoint.Map(beerGroup);
        ExcludeBeerRow.Endpoint.Map(beerGroup);
        ConsolidateBeers.Endpoint.Map(beerGroup);

        var judgeGroup = endpoints.MapGroup("/api/v1/competitions/{competitionId:guid}/imports/judges")
            .RequireAuthorization(Policies.Organizer)
            .WithTags("JudgeImport");

        UploadJudges.Endpoint.Map(judgeGroup);
        GetJudges.Endpoint.Map(judgeGroup);
        EditJudgeRow.Endpoint.Map(judgeGroup);
        ExcludeJudgeRow.Endpoint.Map(judgeGroup);
        ConsolidateJudges.Endpoint.Map(judgeGroup);
    }
}
