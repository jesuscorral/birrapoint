using BirraPoint.Organization.PaymentAccounts.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using BuildingBlocks.Payments;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BirraPoint.Organization.PaymentAccounts.Refresh;

internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, StripeStatusUpdater updater, ILogger<Handler> logger)
    : IRequestHandler<Request, Response>
{
    public async Task<Response> Handle(Request request, CancellationToken cancellationToken)
    {
        var stored = await dbContext.Organizers.AsNoTracking().OwnedBy(currentUser).FirstOrDefaultAsync(cancellationToken);
        if (stored?.StripeAccountId is null)
        {
            return new Response(Connected: false, DetailsSubmitted: false, ChargesEnabled: false, Refreshed: false);
        }

        try
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            var organizer = await updater.UpdateAsync(stored.Id, currentUser.Sub, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new Response(Connected: true, organizer.StripeDetailsSubmitted, organizer.StripeChargesEnabled, Refreshed: true);
        }
        catch (PaymentException exception)
        {
            _ = logger.Report(exception);
            return new Response(Connected: true, stored.StripeDetailsSubmitted, stored.StripeChargesEnabled, Refreshed: false);
        }
    }
}
