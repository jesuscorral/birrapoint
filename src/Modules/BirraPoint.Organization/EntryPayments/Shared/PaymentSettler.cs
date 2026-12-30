using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Entries.Shared;
using BirraPoint.Organization.Integration;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Audit;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.EntryPayments.Shared;

/// <summary>
/// Ends a payment that was charged or that nobody paid, together with its beers (ADR-0052). Call it inside a transaction,
/// which the caller commits. It takes the competition's row and then the payment's, like registering and cancelling, so
/// whatever arrives at once is decided in turn, on what the previous one left. False when there was nothing left to change.
/// </summary>
internal sealed class PaymentSettler(
    OrganizationDbContext dbContext, BosFlagRecalculator bosFlagRecalculator, IAuditWriter auditWriter, TimeProvider timeProvider)
{
    /// <summary>The payment was charged: its beers are registered, all or none (FR-309, FR-317, FR-318).</summary>
    public async Task<bool> ConfirmAsync(
        EntryPayment read, string? paymentIntentId, string actor, CancellationToken cancellationToken)
    {
        var competition = await dbContext.LockCompetitionAsync(read.CompetitionId, cancellationToken);
        var payment = await dbContext.LockPaymentAsync(read.Id, cancellationToken);
        if (competition is null || payment is null || payment.IsSettled)
        {
            return false;
        }

        var now = timeProvider.GetUtcNow();
        var before = payment.StatusAt(now);
        var beers = await BeersOfAsync(payment, cancellationToken);
        if (await CanRegisterAsync(competition, payment, beers, now, cancellationToken))
        {
            await RegisterAsync(payment, beers, paymentIntentId, now, cancellationToken);
            Audit(actor, "EntryPaymentConfirmed", payment, before);
        }
        else
        {
            payment.OweRefund(paymentIntentId, now);
            beers.ForEach(beer => beer.ExpirePayment());
            Audit(actor, "EntryPaymentRefundDue", payment, before);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>Its page or its time ended without a charge (FR-315, FR-316).</summary>
    public async Task<bool> ExpireAsync(EntryPayment read, string actor, CancellationToken cancellationToken)
    {
        await dbContext.LockCompetitionAsync(read.CompetitionId, cancellationToken);
        var payment = await dbContext.LockPaymentAsync(read.Id, cancellationToken);
        if (payment is null || !payment.Expire())
        {
            return false;
        }

        (await BeersOfAsync(payment, cancellationToken)).ForEach(beer => beer.ExpirePayment());
        Audit(actor, "EntryPaymentExpired", payment, EntryPaymentStatus.Pending);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    private Task<List<BeerEntry>> BeersOfAsync(EntryPayment payment, CancellationToken cancellationToken) =>
        dbContext.BeerEntries.Where(e => e.PaymentId == payment.Id).ToListAsync(cancellationToken);

    private async Task<bool> CanRegisterAsync(
        Competition competition, EntryPayment payment, List<BeerEntry> beers, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (competition.State != CompetitionState.Active || beers.Count != payment.Quantity
            || await IsBrewerErasedAsync(payment, cancellationToken))
        {
            return false;
        }

        return payment.StatusAt(now) switch
        {
            // Its places are already counted.
            EntryPaymentStatus.Pending => true,
            EntryPaymentStatus.Expired => await FitAsync(competition, payment, beers, now, cancellationToken),
            _ => false,
        };
    }

    /// <summary>Nobody is left to enter the beers for: the charge is to be returned (FR-318).</summary>
    private Task<bool> IsBrewerErasedAsync(EntryPayment payment, CancellationToken cancellationToken) =>
        dbContext.Participants.AnyAsync(
            p => p.Id == payment.ParticipantId && p.KeycloakUserId.StartsWith(ErasedIdentity.AccountPrefix), cancellationToken);

    /// <summary>The places were free meanwhile, and the organizer may have removed the category: both are checked again.</summary>
    private async Task<bool> FitAsync(
        Competition competition, EntryPayment payment, List<BeerEntry> beers, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var offered = await dbContext.OfferedStylesAsync(competition.Id, cancellationToken);
        if (!beers.TrueForAll(beer => offered.Offers(beer.CompetitionCategoryId, beer.StyleCode)))
        {
            return false;
        }

        var holding = dbContext.BeerEntries.Where(PlaceHolding.At(now));
        var ofBrewer = await holding.CountAsync(e => e.ParticipantId == payment.ParticipantId, cancellationToken);
        if (ofBrewer + beers.Count > EntryRules.MaxBeersPerBrewer)
        {
            return false;
        }

        return competition.EntryLimit is not { } limit
            || await holding.CountAsync(e => e.CompetitionId == competition.Id, cancellationToken) + beers.Count <= limit;
    }

    private async Task RegisterAsync(
        EntryPayment payment, List<BeerEntry> beers, string? paymentIntentId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        payment.Confirm(paymentIntentId, now);
        beers.ForEach(beer => beer.ConfirmPayment());

        // Its handler stages the confirmation email with this save (FR-313).
        var participant = await dbContext.Participants.SingleAsync(p => p.Id == payment.ParticipantId, cancellationToken);
        participant.ConfirmBeers(payment.SubmissionId);
        await dbContext.SaveChangesAsync(cancellationToken);

        // The judges may have changed since the beers were reserved (FR-314).
        await bosFlagRecalculator.RecalculateAsync(payment.CompetitionId, [.. beers.Select(b => b.Id)], cancellationToken);
    }

    private void Audit(string actor, string action, EntryPayment payment, EntryPaymentStatus before) =>
        auditWriter.RecordAs(
            actor, action, nameof(EntryPayment), payment.Id.ToString(),
            before: new { Status = before.ToString() }, after: new { Status = payment.Status.ToString(), Beers = payment.Quantity });
}
