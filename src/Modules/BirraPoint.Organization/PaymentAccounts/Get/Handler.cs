using BirraPoint.Organization.PaymentAccounts.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.PaymentAccounts.Get;

internal sealed class Handler(OrganizationDbContext dbContext, ICurrentUser currentUser) : IRequestHandler<Request, Response>
{
    public async Task<Response> Handle(Request request, CancellationToken cancellationToken) =>
        await dbContext.Organizers.AsNoTracking()
            .OwnedBy(currentUser)
            .Select(o => new Response(o.StripeAccountId != null, o.StripeDetailsSubmitted, o.StripeChargesEnabled))
            .FirstOrDefaultAsync(cancellationToken)
        ?? new Response(Connected: false, DetailsSubmitted: false, ChargesEnabled: false);
}
