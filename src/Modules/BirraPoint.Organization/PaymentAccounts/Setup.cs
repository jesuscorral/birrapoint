using BirraPoint.Common.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Organization.PaymentAccounts;

/// <summary>Maps the endpoints of the organizer's own connected account (contracts/rest-api.md §Payment account):
/// ORGANIZER-only (FR-280).</summary>
internal static class Setup
{
    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/me/organizer/stripe")
            .RequireAuthorization(Policies.Organizer)
            .WithTags("Payment account");

        Get.Endpoint.Map(group);
        Connect.Endpoint.Map(group);
        Refresh.Endpoint.Map(group);
    }
}
