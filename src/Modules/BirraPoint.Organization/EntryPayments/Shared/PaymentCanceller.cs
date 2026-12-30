using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.PaymentAccounts.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Payments;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BirraPoint.Organization.EntryPayments.Shared;

/// <summary>Cancels a pending payment in two steps, so that nobody waits for the provider while holding a lock (FR-303):
/// first its page is closed, and then the payment is cancelled in the caller's transaction.</summary>
internal sealed class PaymentCanceller(
    OrganizationDbContext dbContext, IPaymentGateway gateway, ILogger<PaymentCanceller> logger)
{
    /// <summary>Makes sure that the page can no longer be paid. False when it was paid already. Fails with
    /// <see cref="OrganizationError.PaymentsUnavailable"/> when the provider does not close it.</summary>
    public async Task<bool> ClosePageAsync(EntryPayment payment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payment);
        if (payment.CheckoutId is not { } checkoutId)
        {
            return true;
        }

        try
        {
            await gateway.ExpireCheckoutAsync(payment.StripeAccountId, checkoutId, cancellationToken);
            return true;
        }
        catch (PaymentException exception) when (exception.Error == PaymentError.Rejected)
        {
            // Stripe refuses to close a page that is not open: the reason decides.
            return await StateAsync(payment.StripeAccountId, checkoutId, cancellationToken) switch
            {
                CheckoutState.Expired => true,
                CheckoutState.Paid => false,
                _ => throw logger.Report(exception),
            };
        }
        catch (PaymentException exception)
        {
            throw logger.Report(exception);
        }
    }

    /// <summary>Cancels the payment and withdraws its beers. The caller holds the rows of the competition and the payment,
    /// saves and audits. <paramref name="closedCheckoutId"/> is the page that <see cref="ClosePageAsync"/> closed, if it had
    /// one. Returns the beers withdrawn, or null when there was nothing left to cancel.</summary>
    public async Task<int?> CancelAsync(EntryPayment payment, string? closedCheckoutId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payment);

        // A page that was still being opened when the payment was read may be payable by now.
        if (!string.Equals(payment.CheckoutId, closedCheckoutId, StringComparison.Ordinal))
        {
            throw OrganizationException.PaymentsUnavailable(
                new PaymentException(PaymentError.ProviderUnavailable, "The payment page was being opened."));
        }

        if (!payment.Cancel(pageClosed: closedCheckoutId is not null))
        {
            return null;
        }

        var beers = await dbContext.BeerEntries.Where(e => e.PaymentId == payment.Id).ToListAsync(cancellationToken);
        beers.ForEach(beer => beer.Withdraw());
        return beers.Count;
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
}
