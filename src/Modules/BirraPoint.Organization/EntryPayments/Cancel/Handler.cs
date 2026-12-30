using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Entries.Shared;
using BirraPoint.Organization.EntryPayments.Shared;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Audit;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.EntryPayments.Cancel;

/// <summary>Withdraws every beer of a pending payment, but only once its page can no longer be paid (FR-303). The page is
/// closed before any lock is taken, so nobody waits for Stripe.</summary>
internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, PaymentCanceller canceller, IAuditWriter auditWriter,
    TimeProvider timeProvider)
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

        if (!await canceller.ClosePageAsync(payment, cancellationToken))
        {
            throw OrganizationException.PaymentNotPending(EntryPaymentStatus.Paid);
        }

        await WithdrawAsync(payment, cancellationToken);
        return true;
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

        if (await canceller.CancelAsync(payment, read.CheckoutId, cancellationToken) is not { } withdrawnBeers)
        {
            // Another request got here first; only a payment made meanwhile matters.
            if (payment.IsSettled)
            {
                throw OrganizationException.PaymentNotPending(payment.Status);
            }

            return;
        }

        auditWriter.Record(
            "EntryPaymentCancelled", nameof(EntryPayment), payment.Id.ToString(), after: new { WithdrawnBeers = withdrawnBeers });
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
