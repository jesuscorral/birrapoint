using BirraPoint.Common.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Import;

/// <summary>Maps the beer entry import (contracts/rest-api.md §Beer Entry Import), ORGANIZER-only.</summary>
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
    }
}
