using BirraPoint.Organization.Accounts.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using BuildingBlocks.Keycloak.Admin;
using MediatR;

namespace BirraPoint.Organization.Accounts.GrantRole;

/// <summary>Roles live only in Keycloak (ADR-0049): nothing is stored here. A Keycloak failure surfaces as the generic
/// <c>500</c>, and the client retries, which is safe because the grant is idempotent (FR-201).</summary>
internal sealed class Handler(OrganizationDbContext dbContext, ICurrentUser currentUser, IKeycloakAdminClient keycloakAdminClient)
    : IRequestHandler<Request, Unit>
{
    public async Task<Unit> Handle(Request request, CancellationToken cancellationToken)
    {
        await dbContext.EnsureTakesRolesAsync(currentUser.Sub, cancellationToken);
        await keycloakAdminClient.GrantRealmRoleAsync(currentUser.Sub, request.Role!, cancellationToken);
        return Unit.Value;
    }
}
