using BirraPoint.Organization.Domain;
using BirraPoint.Organization.EntryPayments.Shared;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.PaymentAccounts.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Payments;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BirraPoint.Organization.PaymentNotifications.Receive;

/// <summary>Applies what a signed notification says about a connected account (FR-284) or a payment page (FR-309, FR-315).
/// One that changes nothing is answered like any other: repeating it would not help.</summary>
internal sealed partial class Handler(
    OrganizationDbContext dbContext, IPaymentGateway gateway, StripeStatusUpdater updater, PaymentSettler settler,
    TimeProvider timeProvider, ILogger<Handler> logger)
    : IRequestHandler<Request, Unit>
{
    private const string Actor = "stripe-webhook";

    public async Task<Unit> Handle(Request request, CancellationToken cancellationToken)
    {
        try
        {
            var notification = gateway.ReadWebhook(request.Payload, request.Signature);
            if (notification.Checkout is { } checkout)
            {
                await ApplyAsync(notification, checkout, cancellationToken);
            }
            else if (await FindOrganizerAsync(notification, cancellationToken) is { } organizerId)
            {
                await OnceAsync(
                    notification,
                    async () =>
                    {
                        // The status is read again instead of taken from the notification, which may be older than another one.
                        await updater.UpdateAsync(organizerId, Actor, cancellationToken);
                        return true;
                    },
                    cancellationToken);
            }
        }
        catch (PaymentException exception) when (exception.Error == PaymentError.InvalidNotification)
        {
            throw new OrganizationException(OrganizationError.InvalidWebhookSignature);
        }
        catch (PaymentException exception)
        {
            // Not a 2xx, so Stripe delivers it again.
            throw logger.Report(exception);
        }

        return Unit.Value;
    }

    /// <summary>Null when the notification changes nobody: another type, an account of no organizer, or an origin that is
    /// not the account it describes (FR-285).</summary>
    private async Task<Guid?> FindOrganizerAsync(PaymentNotification notification, CancellationToken cancellationToken)
    {
        if (notification.Account is not { } account
            || !string.Equals(notification.ConnectedAccountId, account.ConnectedAccountId, StringComparison.Ordinal))
        {
            return null;
        }

        return await dbContext.Organizers
            .Where(o => o.StripeAccountId == account.ConnectedAccountId)
            .Select(o => (Guid?)o.Id)
            .SingleOrDefaultAsync(cancellationToken);
    }

    private async Task ApplyAsync(
        PaymentNotification notification, CheckoutNotification checkout, CancellationToken cancellationToken)
    {
        // By the page, which only the server knew, and never by what the notification says about itself.
        var payment = await dbContext.EntryPayments
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.CheckoutId == checkout.CheckoutId, cancellationToken);
        if (payment is null)
        {
            LogUnknownPage(notification.ProviderType);
            return;
        }

        var completed = notification.Type == PaymentNotificationType.CheckoutCompleted;
        if (Mismatch(payment, notification, checkout, completed) is { } mismatch)
        {
            LogMismatch(payment.Id, mismatch);
            return;
        }

        if (completed && !checkout.IsPaid)
        {
            LogUnpaid(payment.Id);
            return;
        }

        await OnceAsync(
            notification,
            () => completed
                ? settler.ConfirmAsync(payment, checkout.PaymentIntentId, Actor, cancellationToken)
                : settler.ExpireAsync(payment, Actor, cancellationToken),
            cancellationToken);
    }

    /// <summary>What differs from the stored payment, if anything (FR-310).</summary>
    private static string? Mismatch(
        EntryPayment payment, PaymentNotification notification, CheckoutNotification checkout, bool completed)
    {
        if (!string.Equals(notification.ConnectedAccountId, payment.StripeAccountId, StringComparison.Ordinal))
        {
            return "account";
        }

        if (!completed)
        {
            return null;
        }

        if (checkout.AmountTotalCents != payment.TotalCents)
        {
            return "amount";
        }

        return string.Equals(checkout.Currency, payment.Currency, StringComparison.OrdinalIgnoreCase) ? null : "currency";
    }

    /// <summary>Applies a notification once, and remembers it only if it changed something (FR-284, FR-311).</summary>
    private async Task OnceAsync(PaymentNotification notification, Func<Task<bool>> apply, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // A simultaneous repeat waits here for the first one to commit, and then inserts nothing (FR-284).
        var inserted = await dbContext.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO organization."StripeWebhookEvents" ("EventId", "Type", "ReceivedAt")
            VALUES ({notification.Id}, {notification.ProviderType}, {timeProvider.GetUtcNow()})
            ON CONFLICT ("EventId") DO NOTHING
            """,
            cancellationToken);
        if (inserted > 0 && await apply())
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "A {NotificationType} notification is about a page of no payment.")]
    private partial void LogUnknownPage(string notificationType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A payment notification does not match payment {PaymentId}: {Mismatch}.")]
    private partial void LogMismatch(Guid paymentId, string mismatch);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The page of payment {PaymentId} was completed without a charge.")]
    private partial void LogUnpaid(Guid paymentId);
}
