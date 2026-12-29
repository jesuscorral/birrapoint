using BirraPoint.Organization.Domain;

namespace BirraPoint.Api.UnitTests.Modules.Organization.Domain;

/// <summary>The payment of one form and the places its beers hold (FR-294, FR-299, FR-300).</summary>
public sealed class EntryPaymentTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 10, 0, 0, 750, TimeSpan.Zero);

    private static EntryPayment Reserve() => EntryPayment.Reserve(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 850, 3, "acct_1", Now);

    private static BeerEntry Beer(BeerEntryStatus status, DateTimeOffset? reservedUntil = null) => new()
    {
        StyleCode = "21A",
        BlindCode = "AB12",
        Status = status,
        ReservedUntil = reservedUntil,
    };

    [Fact]
    public void ThePlaceOutlivesThePageAndThePageOutlivesTheMinimum()
    {
        var payment = Reserve();

        Assert.Equal(2550, payment.TotalCents);
        Assert.True(payment.PayUntil - Now > TimeSpan.FromMinutes(30));
        Assert.True(payment.ReservedUntil - payment.PayUntil >= TimeSpan.FromMinutes(3));
        // A repeated request must carry the same value, so nothing below the second is kept.
        Assert.Equal(0, payment.PayUntil.Millisecond);
    }

    [Fact]
    public void APendingPaymentIsContinuedWhileThePageLivesAndExpiresWithItsPlaces()
    {
        var payment = Reserve();

        Assert.True(payment.CanContinueAt(payment.PayUntil.AddSeconds(-1)));
        Assert.False(payment.CanContinueAt(payment.PayUntil));
        Assert.Equal(EntryPaymentStatus.Pending, payment.StatusAt(payment.ReservedUntil.AddSeconds(-1)));
        Assert.Equal(EntryPaymentStatus.Expired, payment.StatusAt(payment.ReservedUntil));
    }

    [Fact]
    public void CancellingIsFinalAndHappensOnce()
    {
        var payment = Reserve();

        Assert.True(payment.Cancel());
        Assert.False(payment.Cancel());
        Assert.Equal(EntryPaymentStatus.Cancelled, payment.StatusAt(Now));
        Assert.False(payment.CanContinueAt(Now));
    }

    [Fact]
    public void TheReservationAsksForItsOwnExpiry()
    {
        var payment = Reserve();

        Assert.Equal(new EntryPaymentReserved(payment.Id, payment.ReservedUntil), Assert.Single(payment.DomainEvents));
    }

    [Fact]
    public void AConfirmationCountsOnceAlsoAfterExpiring()
    {
        var payment = Reserve();

        Assert.True(payment.Expire());
        Assert.False(payment.Expire());
        Assert.False(payment.Cancel());
        payment.Confirm("pi_1", Now);

        Assert.Equal((EntryPaymentStatus.Paid, "pi_1", Now), (payment.Status, payment.PaymentIntentId, payment.ConfirmedAt));
        Assert.True(payment.IsSettled);
        Assert.False(payment.Expire());
        Assert.False(payment.Cancel(pageClosed: true));
        Assert.Throws<InvalidOperationException>(() => payment.Confirm("pi_2", Now));
        Assert.Throws<InvalidOperationException>(() => payment.OweRefund("pi_2", Now));
    }

    [Fact]
    public void ACancelledPaymentThatWasChargedIsOnlyReturned()
    {
        var payment = Reserve();
        payment.Cancel();

        Assert.Throws<InvalidOperationException>(() => payment.Confirm("pi_1", Now));
        payment.OweRefund("pi_1", Now);

        Assert.Equal((EntryPaymentStatus.RefundDue, "pi_1"), (payment.Status, payment.PaymentIntentId));
        Assert.True(payment.IsSettled);
        Assert.Contains(new EntryPaymentRefundDue(payment.Id), payment.DomainEvents);
    }

    [Fact]
    public void APaymentWhosePageWasNeverOpenedIsAbandonedAlsoOnceExpired()
    {
        var payment = Reserve();
        Assert.False(payment.IsAbandonedAt(Now));

        payment.Expire();

        Assert.True(payment.IsAbandonedAt(payment.ReservedUntil));
    }

    [Fact]
    public void ABeerFollowsItsPayment()
    {
        var paid = Beer(BeerEntryStatus.PendingPayment, Now);
        var late = Beer(BeerEntryStatus.PendingPayment, Now);
        var withdrawn = Beer(BeerEntryStatus.Withdrawn);

        paid.ConfirmPayment();
        paid.ExpirePayment();
        late.ExpirePayment();
        withdrawn.ExpirePayment();

        Assert.Equal((BeerEntryStatus.Registered, BeerEntryStatus.Expired, BeerEntryStatus.Withdrawn), (paid.Status, late.Status, withdrawn.Status));
        late.ConfirmPayment();
        Assert.Equal(BeerEntryStatus.Registered, late.Status);
        Assert.Throws<InvalidOperationException>(withdrawn.ConfirmPayment);
    }

    [Fact]
    public void ABeerHoldsItsPlaceWhileRegisteredOrReserved()
    {
        var holds = PlaceHolding.At(Now).Compile();

        Assert.True(holds(Beer(BeerEntryStatus.Registered)));
        Assert.True(holds(Beer(BeerEntryStatus.PendingPayment, Now.AddSeconds(1))));
        Assert.False(holds(Beer(BeerEntryStatus.PendingPayment, Now)));
        Assert.False(holds(Beer(BeerEntryStatus.Expired, Now.AddSeconds(1))));
        Assert.False(holds(Beer(BeerEntryStatus.Withdrawn)));
        Assert.Equal(BeerEntryStatus.Expired, Beer(BeerEntryStatus.PendingPayment, Now).StatusAt(Now));
    }
}
