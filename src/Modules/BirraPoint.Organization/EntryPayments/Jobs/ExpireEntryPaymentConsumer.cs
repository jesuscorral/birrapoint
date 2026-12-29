using BirraPoint.Common.Messaging;
using BirraPoint.Common.Persistence;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.EntryPayments.Shared;
using BirraPoint.Organization.Persistence;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.EntryPayments.Jobs;

/// <summary>Expires a payment whose places ended and that Stripe never notified (FR-316). A payment that ended in any
/// other way stays as it is; one whose time is not over yet is looked at again when it is.</summary>
internal sealed class ExpireEntryPaymentConsumer(
    OrganizationDbContext dbContext, PaymentSettler settler, IOutboxPublisher background, SharedTransaction sharedTransaction,
    TimeProvider timeProvider)
    : IConsumer<ExpireEntryPayment>
{
    private const string Actor = "payment-expiry";

    public async Task Consume(ConsumeContext<ExpireEntryPayment> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var cancellationToken = context.CancellationToken;
        var paymentId = context.Message.PaymentId;

        // The delivery's transaction holds the locks until the expiry commits.
        sharedTransaction.Enlist(dbContext);
        var payment = await dbContext.EntryPayments.AsNoTracking().SingleOrDefaultAsync(p => p.Id == paymentId, cancellationToken);
        if (payment is not { Status: EntryPaymentStatus.Pending })
        {
            return;
        }

        var left = payment.ReservedUntil - timeProvider.GetUtcNow();
        if (left > TimeSpan.Zero)
        {
            await background.PublishAsync(context.Message, left, cancellationToken);
            return;
        }

        await settler.ExpireAsync(payment, Actor, cancellationToken);
    }
}
