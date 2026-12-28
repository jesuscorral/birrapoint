using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.PaymentAccounts.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Audit;
using BuildingBlocks.Payments;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace BirraPoint.Organization.Entries.Shared;

/// <summary>
/// Gives a reserved payment its page in Stripe. It runs once the reservation is committed, so that no lock is held while
/// Stripe answers. However many times it runs for a payment there is one page, because the request is always the same
/// (FR-296); if there can be none, the reservation is undone (FR-297).
/// </summary>
internal sealed class CheckoutOpener(
    OrganizationDbContext dbContext, IPaymentGateway gateway, IAuditWriter auditWriter, TimeProvider timeProvider,
    IConfiguration configuration, ILogger<CheckoutOpener> logger)
{
    /// <summary>The address of the page, or null when the payment can no longer be continued or another send is still
    /// opening its page. It cannot be cancelled: the reservation is already stored, and a brewer who leaves now must not
    /// leave it without a page.</summary>
    public async Task<string?> OpenAsync(Guid paymentId)
    {
        var cancellationToken = CancellationToken.None;

        // What the caller tracked is from before its commit.
        dbContext.ChangeTracker.Clear();
        var payment = await dbContext.EntryPayments.AsNoTracking().SingleOrDefaultAsync(p => p.Id == paymentId, cancellationToken)
            ?? throw Undone();
        if (payment.CheckoutUrl is not null || !payment.CanContinueAt(timeProvider.GetUtcNow()))
        {
            return AddressOf(payment);
        }

        CheckoutSession page;
        try
        {
            page = await gateway.CreateCheckoutAsync(await RequestAsync(payment, cancellationToken), cancellationToken);
        }
        catch (PaymentException exception) when (exception.Error == PaymentError.AlreadyInProgress)
        {
            // The other send stores the page or undoes the reservation.
            return await dbContext.EntryPayments
                .Where(p => p.Id == paymentId)
                .Select(p => p.CheckoutUrl)
                .SingleOrDefaultAsync(cancellationToken);
        }
        catch (PaymentException exception)
        {
            // Another send of the same form may have succeeded meanwhile.
            return await UndoAsync(payment, cancellationToken) ?? throw logger.Report(exception);
        }

        return await KeepAsync(payment, page, cancellationToken);
    }

    private static OrganizationException Undone() =>
        OrganizationException.PaymentsUnavailable(new PaymentException(PaymentError.ProviderUnavailable, "The reservation was undone."));

    private string? AddressOf(EntryPayment payment) =>
        payment.CanContinueAt(timeProvider.GetUtcNow()) ? payment.CheckoutUrl : null;

    private async Task<CheckoutRequest> RequestAsync(EntryPayment payment, CancellationToken cancellationToken)
    {
        var competition = await dbContext.Competitions
            .Where(c => c.Id == payment.CompetitionId)
            .Select(c => c.Name)
            .SingleAsync(cancellationToken);
        return new CheckoutRequest
        {
            ConnectedAccountId = payment.StripeAccountId,
            Description = $"Inscripción de cerveza: {competition}",
            AmountPerUnitCents = payment.UnitPriceCents,
            Currency = payment.Currency,
            Quantity = payment.Quantity,
            IdempotencyKey = $"entry-payment-{payment.Id:N}",
            ExpiresAt = payment.PayUntil,
            SuccessUrl = PageUrl(payment.Id, "success"),
            CancelUrl = PageUrl(payment.Id, "cancel"),
            Metadata = new Dictionary<string, string>(StringComparer.Ordinal) { ["payment"] = payment.Id.ToString() },
        };
    }

    /// <summary>Fixed by configuration, never taken from the request (FR-295).</summary>
    private Uri PageUrl(Guid paymentId, string outcome)
    {
        var baseUrl = configuration["Frontend:BaseUrl"] ?? throw new InvalidOperationException("Frontend:BaseUrl is not configured.");
        return new Uri($"{baseUrl.TrimEnd('/')}/brewer/payments/{paymentId}?checkout={outcome}");
    }

    private async Task<string?> KeepAsync(EntryPayment reserved, CheckoutSession page, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var payment = await dbContext.LockPaymentAsync(reserved.Id, cancellationToken) ?? throw Undone();
        if (payment.CheckoutId is not null)
        {
            return AddressOf(payment);
        }

        if (payment.Status != EntryPaymentStatus.Pending)
        {
            await CloseAsync(reserved, page, cancellationToken);
            return null;
        }

        payment.PageOpened(page.Id, page.Url);
        auditWriter.Record(
            "EntryPaymentCreated", nameof(EntryPayment), payment.Id.ToString(),
            after: new { payment.CompetitionId, payment.Quantity, payment.UnitPriceCents, payment.Currency });
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return payment.CheckoutUrl;
    }

    /// <summary>The payment was cancelled while its page was being opened. Nobody has the address, so if it cannot be closed
    /// it expires unpaid.</summary>
    private async Task CloseAsync(EntryPayment payment, CheckoutSession page, CancellationToken cancellationToken)
    {
        try
        {
            await gateway.ExpireCheckoutAsync(payment.StripeAccountId, page.Id, cancellationToken);
        }
        catch (PaymentException exception)
        {
            _ = logger.Report(exception);
        }
    }

    /// <summary>Null when the reservation was undone; the address when another send already has the page.</summary>
    private async Task<string?> UndoAsync(EntryPayment reserved, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await dbContext.LockCompetitionAsync(reserved.CompetitionId, cancellationToken);
        var payment = await dbContext.LockPaymentAsync(reserved.Id, cancellationToken);
        if (payment is null)
        {
            return null;
        }

        if (payment.CheckoutId is not null)
        {
            return AddressOf(payment);
        }

        await dbContext.DiscardAsync(payment, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }
}
