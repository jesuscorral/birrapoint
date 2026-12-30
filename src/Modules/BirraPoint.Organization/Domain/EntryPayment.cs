using BirraPoint.Common.Domain;
using BuildingBlocks.Payments;

namespace BirraPoint.Organization.Domain;

/// <summary>The one payment of a registration form (FR-293). It keeps what will be charged and to whom, so that a
/// confirmation can be checked against it whatever changes later (ADR-0052).</summary>
internal class EntryPayment : Entity
{
    /// <summary>The provider counts its minimum when it creates the page, a moment after the reservation.</summary>
    private static readonly TimeSpan PageLifetime = CheckoutRequest.MinimumLifetime + TimeSpan.FromMinutes(1);

    /// <summary>A page is never payable once its places are free (FR-300).</summary>
    private static readonly TimeSpan PlaceLifetime = PageLifetime + TimeSpan.FromMinutes(4);

    // For EF Core only.
    private EntryPayment()
    {
    }

    public Guid CompetitionId { get; private set; }

    public Guid ParticipantId { get; private set; }

    /// <summary>The form that created it: one payment each (FR-296).</summary>
    public Guid SubmissionId { get; private set; }

    public int UnitPriceCents { get; private set; }

    public int Quantity { get; private set; }

    public string Currency { get; private set; } = PriceRules.Currency;

    /// <summary>The account that takes the charge. Never sent to the browser (FR-306).</summary>
    public string StripeAccountId { get; private set; } = string.Empty;

    public EntryPaymentStatus Status { get; private set; }

    /// <summary>Null only while the page is being opened. Never sent to the browser (FR-306).</summary>
    public string? CheckoutId { get; private set; }

    public string? CheckoutUrl { get; private set; }

    /// <summary>When the page stops taking the payment.</summary>
    public DateTimeOffset PayUntil { get; private set; }

    /// <summary>When the places of its beers are free again.</summary>
    public DateTimeOffset ReservedUntil { get; private set; }

    /// <summary>The provider's reference of the charge, only for the organizer (FR-312, FR-319).</summary>
    public string? PaymentIntentId { get; private set; }

    public DateTimeOffset? ConfirmedAt { get; private set; }

    /// <summary>It was charged and what that meant is decided: nothing changes it any more.</summary>
    public bool IsSettled => Status is EntryPaymentStatus.Paid or EntryPaymentStatus.RefundDue;

    public long TotalCents => (long)UnitPriceCents * Quantity;

    public static EntryPayment Reserve(
        Guid competitionId, Guid participantId, Guid submissionId, int unitPriceCents, int quantity, string stripeAccountId, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(unitPriceCents);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        ArgumentException.ThrowIfNullOrWhiteSpace(stripeAccountId);

        // To the second: a repeated request to the provider must be identical, and the database keeps less than .NET.
        var start = DateTimeOffset.FromUnixTimeSeconds(now.ToUnixTimeSeconds());
        var payment = new EntryPayment
        {
            CompetitionId = competitionId,
            ParticipantId = participantId,
            SubmissionId = submissionId,
            UnitPriceCents = unitPriceCents,
            Quantity = quantity,
            StripeAccountId = stripeAccountId,
            PayUntil = start + PageLifetime,
            ReservedUntil = start + PlaceLifetime,
        };
        payment.Raise(new EntryPaymentReserved(payment.Id, payment.ReservedUntil));
        return payment;
    }

    /// <summary>Pending past its places reads as expired, even if nothing has marked it yet (FR-299).</summary>
    public EntryPaymentStatus StatusAt(DateTimeOffset now) =>
        Status == EntryPaymentStatus.Pending && now >= ReservedUntil ? EntryPaymentStatus.Expired : Status;

    public bool CanContinueAt(DateTimeOffset now) => Status == EntryPaymentStatus.Pending && now < PayUntil;

    /// <summary>True when the page was never opened and the provider would no longer accept its time limit.</summary>
    public bool IsAbandonedAt(DateTimeOffset now) =>
        Status is EntryPaymentStatus.Pending or EntryPaymentStatus.Expired
        && CheckoutId is null && PayUntil - now < CheckoutRequest.MinimumLifetime;

    public void PageOpened(string checkoutId, Uri url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(checkoutId);
        ArgumentNullException.ThrowIfNull(url);
        if (Status != EntryPaymentStatus.Pending || CheckoutId is not null)
        {
            throw new InvalidOperationException("Only a pending payment without a page gets one.");
        }

        CheckoutId = checkoutId;
        CheckoutUrl = url.AbsoluteUri;
    }

    /// <summary>It was paid and its beers are registered, by the caller. A late confirmation revives an expired payment
    /// (FR-317), never a cancelled one.</summary>
    public void Confirm(string? paymentIntentId, DateTimeOffset now)
    {
        if (Status is not (EntryPaymentStatus.Pending or EntryPaymentStatus.Expired))
        {
            throw new InvalidOperationException("Only a pending or expired payment is confirmed.");
        }

        Settle(EntryPaymentStatus.Paid, paymentIntentId, now);
    }

    /// <summary>It was paid and its beers cannot be registered (FR-318). Both sides are told.</summary>
    public void OweRefund(string? paymentIntentId, DateTimeOffset now)
    {
        if (IsSettled)
        {
            throw new InvalidOperationException("The payment is already settled.");
        }

        Settle(EntryPaymentStatus.RefundDue, paymentIntentId, now);
        Raise(new EntryPaymentRefundDue(Id));
    }

    private void Settle(EntryPaymentStatus status, string? paymentIntentId, DateTimeOffset now)
    {
        Status = status;
        PaymentIntentId = paymentIntentId;
        ConfirmedAt = now;
    }

    /// <summary>False when it was not pending. The caller expires its beers.</summary>
    public bool Expire()
    {
        if (Status != EntryPaymentStatus.Pending)
        {
            return false;
        }

        Status = EntryPaymentStatus.Expired;
        return true;
    }

    /// <summary>Forgets the address of the page, which shows the payer's data (FR-358). Everything that finds the charge
    /// stays.</summary>
    public void ErasePage() => CheckoutUrl = null;

    /// <summary>False when there was nothing to cancel. The caller withdraws its beers. An expired payment is cancelled only
    /// by the cancellation that closed its page: the notification of that may have come first (ADR-0052).</summary>
    public bool Cancel(bool pageClosed = false)
    {
        if (Status != EntryPaymentStatus.Pending && !(pageClosed && Status == EntryPaymentStatus.Expired))
        {
            return false;
        }

        Status = EntryPaymentStatus.Cancelled;
        return true;
    }
}
