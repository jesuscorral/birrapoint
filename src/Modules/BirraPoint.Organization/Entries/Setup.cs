using BirraPoint.Common.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.Entries;

/// <summary>Maps the brewer's endpoints (contracts/rest-api.md §Brewer registration), BREWER-only, and the organizer's
/// view of the entries of a competition (§Entries (organizer)), ORGANIZER-only.</summary>
internal static class Setup
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/competitions/by-slug/{slug}")
            .RequireAuthorization(Policies.Brewer)
            .WithTags("Brewer registration");

        GetForm.Endpoint.Map(group);
        Register.Endpoint.Map(group);

        var mine = endpoints.MapGroup("/api/v1/me/entries")
            .RequireAuthorization(Policies.Brewer)
            .WithTags("My beers");

        ListMine.Endpoint.Map(mine);
        GetMine.Endpoint.Map(mine);
        Edit.Endpoint.Map(mine);
        Withdraw.Endpoint.Map(mine);

        var registrations = endpoints.MapGroup("/api/v1/competitions/{competitionId:guid}/registrations")
            .RequireAuthorization(Policies.Organizer)
            .WithTags("Entries");

        ListRegistrations.Endpoint.Map(registrations);
        ExportRegistrations.Endpoint.Map(registrations);
    }
}
