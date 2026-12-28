using BirraPoint.Organization.Entries.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.EntryPayments.Get;

/// <summary>Only reads: coming back from the payment page proves nothing (FR-304).</summary>
internal sealed class Handler(OrganizationDbContext dbContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        var payment = await dbContext.PaymentsOf(currentUser.Sub)
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == request.PaymentId, cancellationToken);
        if (payment is null)
        {
            return null;
        }

        var competition = await dbContext.Competitions
            .Where(c => c.Id == payment.CompetitionId)
            .Select(c => new { c.Name, c.Slug })
            .SingleAsync(cancellationToken);
        var beers = await dbContext.BeerEntries
            .Where(e => e.PaymentId == payment.Id)
            // Ids of the same millisecond have no order, and the page asks again and again.
            .OrderBy(e => e.BeerName)
            .ThenBy(e => e.Id)
            .Select(e => new PaidBeer(e.Id, e.BeerName))
            .ToListAsync(cancellationToken);

        var now = timeProvider.GetUtcNow();
        return new Response(
            payment.Id, competition.Name, competition.Slug!, payment.StatusAt(now), beers, payment.UnitPriceCents, payment.TotalCents,
            payment.Currency, payment.PayUntil, payment.CanContinueAt(now));
    }
}
