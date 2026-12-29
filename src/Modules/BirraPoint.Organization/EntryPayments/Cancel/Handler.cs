using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Entries.Shared;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.PaymentAccounts.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Audit;
using BuildingBlocks.Identity;
using BuildingBlocks.Payments;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BirraPoint.Organization.EntryPayments.Cancel;

/// <summary>Withdraws every beer of a pending payment, but only once its page can no longer be paid (FR-303). The page is
/// closed before any lock is taken, so nobody waits for Stripe.</summary>
internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, IPaymentGateway gateway, IAuditWriter auditWriter,
    TimeProvider timeProvider, ILogger<Handler> logger)
    : IRequestHandler<Request, bool>
{
    public async Task<bool> Handle(Request request, CancellationToken cancellationToken)
    {
        var payment = await dbContext.PaymentsOf(currentUser.Sub)
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == request.PaymentId, cancellationToken);
        if (payment is null)
        {
            return false;
        }

        switch (payment.StatusAt(timeProvider.GetUtcNow()))
        {
            case EntryPaymentStatus.Cancelled:
            case EntryPaymentStatus.Expired:
                return true;
            case EntryPaymentStatus.Paid:
            case EntryPaymentStatus.RefundDue:
                throw OrganizationException.PaymentNotPending(payment.Status);
        }

        if (payment.CheckoutId is { } checkoutId)
        {
            await ClosePageAsync(payment.StripeAccountId, checkoutId, cancellationToken);
        }

        await WithdrawAsync(payment, cancellationToken);
        return true;
    }

    private async Task ClosePageAsync(string accountId, string checkoutId, CancellationToken cancellationToken)
    {
        try
        {
            await gateway.ExpireCheckoutAsync(accountId, checkoutId, cancellationToken);
        }
        catch (PaymentException exception) when (exception.Error == PaymentError.Rejected)
        {
            // Stripe refuses to close a page that is not open: the reason decides.
            switch (await StateAsync(accountId, checkoutId, cancellationToken))
            {
                case CheckoutState.Expired:
                    return;
                case CheckoutState.Paid:
                    throw OrganizationException.PaymentNotPending(EntryPaymentStatus.Paid);
                default:
                    throw logger.Report(exception);
            }
        }
        catch (PaymentException exception)
        {
            throw logger.Report(exception);
        }
    }

    private async Task<CheckoutState> StateAsync(string accountId, string checkoutId, CancellationToken cancellationToken)
    {
        try
        {
            return await gateway.GetCheckoutStateAsync(accountId, checkoutId, cancellationToken);
        }
        catch (PaymentException exception)
        {
            throw logger.Report(exception);
        }
    }

    private async Task WithdrawAsync(EntryPayment read, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await dbContext.LockCompetitionAsync(read.CompetitionId, cancellationToken);
        var payment = await dbContext.LockPaymentAsync(read.Id, cancellationToken);
        if (payment is null)
        {
            return;
        }

        // A page that was still being opened when the payment was read may be payable by now.
        if (!string.Equals(payment.CheckoutId, read.CheckoutId, StringComparison.Ordinal))
        {
            throw OrganizationException.PaymentsUnavailable(
                new PaymentException(PaymentError.ProviderUnavailable, "The payment page was being opened."));
        }

        if (!payment.Cancel(pageClosed: read.CheckoutId is not null))
        {
            // Another request got here first; only a payment made meanwhile matters.
            if (payment.IsSettled)
            {
                throw OrganizationException.PaymentNotPending(payment.Status);
            }

            return;
        }

        var beers = await dbContext.BeerEntries.Where(e => e.PaymentId == payment.Id).ToListAsync(cancellationToken);
        beers.ForEach(beer => beer.Withdraw());
        auditWriter.Record(
            "EntryPaymentCancelled", nameof(EntryPayment), payment.Id.ToString(), after: new { WithdrawnBeers = beers.Count });
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
