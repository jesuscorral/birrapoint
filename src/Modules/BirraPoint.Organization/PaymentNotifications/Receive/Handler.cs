using BirraPoint.Organization.Errors;
using BirraPoint.Organization.PaymentAccounts.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Payments;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BirraPoint.Organization.PaymentNotifications.Receive;

internal sealed class Handler(
    OrganizationDbContext dbContext, IPaymentGateway gateway, StripeStatusUpdater updater, TimeProvider timeProvider,
    ILogger<Handler> logger)
    : IRequestHandler<Request, Unit>
{
    private const string Actor = "stripe-webhook";

    public async Task<Unit> Handle(Request request, CancellationToken cancellationToken)
    {
        try
        {
            var notification = gateway.ReadWebhook(request.Payload, request.Signature);
            if (await FindOrganizerAsync(notification, cancellationToken) is { } organizerId)
            {
                await ApplyAsync(notification, organizerId, cancellationToken);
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

    private async Task ApplyAsync(PaymentNotification notification, Guid organizerId, CancellationToken cancellationToken)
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
        if (inserted == 0)
        {
            return;
        }

        // The status is read again instead of taken from the notification, which may be older than another one.
        await updater.UpdateAsync(organizerId, Actor, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
