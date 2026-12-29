using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Entries.Shared;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using BuildingBlocks.Payments;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.EntryPayments.Continue;

/// <summary>Leads back to the page already open; it never creates another or extends the time limit (FR-302).</summary>
internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, CheckoutOpener checkoutOpener, TimeProvider timeProvider)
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

        var status = payment.StatusAt(timeProvider.GetUtcNow());
        if (status is EntryPaymentStatus.Paid or EntryPaymentStatus.Cancelled or EntryPaymentStatus.RefundDue)
        {
            throw OrganizationException.PaymentNotPending(status);
        }

        // Asks Stripe only if the process stopped before the page was stored.
        if (await checkoutOpener.OpenAsync(payment.Id) is { } url)
        {
            return new Response(url);
        }

        throw payment.CanContinueAt(timeProvider.GetUtcNow())
            ? OrganizationException.PaymentsUnavailable(
                new PaymentException(PaymentError.AlreadyInProgress, "The payment page is being opened."))
            : new OrganizationException(OrganizationError.PaymentExpired, "This payment can no longer be continued.");
    }
}
