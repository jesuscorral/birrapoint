using BirraPoint.Common.Security;
using BirraPoint.Organization.Features.Competitions.Features.ChangeCompetitionState;
using BirraPoint.Organization.Features.Competitions.Features.CreateCompetition;
using BirraPoint.Organization.Features.Competitions.Features.GetCompetition;
using BirraPoint.Organization.Features.Competitions.Features.GetCompetitionCategories;
using BirraPoint.Organization.Features.Competitions.Features.GetEntriesList;
using BirraPoint.Organization.Features.Competitions.Features.ListCompetitions;
using BirraPoint.Organization.Features.Competitions.Features.SetCompetitionCategories;
using BirraPoint.Organization.Features.Competitions.Features.UpdateCompetition;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Features.Competitions;

/// <summary>Maps every Competitions endpoint (contracts/rest-api.md §Competitions) — ORGANIZER-only.</summary>
internal static class BaseCompetitionsEndpoints
{
    public static IEndpointRouteBuilder MapCompetitionsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/competitions")
            .RequireAuthorization(Policies.Organizer)
            .WithTags("Competitions");

        group.MapCreateCompetitionEndpoint()
            .MapListCompetitionsEndpoint()
            .MapGetCompetitionEndpoint()
            .MapUpdateCompetitionEndpoint()
            .MapChangeCompetitionStateEndpoint()
            .MapGetCompetitionCategoriesEndpoint()
            .MapSetCompetitionCategoriesEndpoint()
            .MapGetEntriesListEndpoint();

        return endpoints;
    }
}
