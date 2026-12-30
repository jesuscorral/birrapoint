using BirraPoint.Contracts.Catalog;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Entries.Shared;

/// <summary>An entry for the organizer, with what the list and the file show of it. <c>Payment</c> is null when free.</summary>
internal sealed record CompetitionRegistration(
    BeerEntry Entry, Participant Brewer, EntryPayment? Payment, string? CategoryName, string StyleName)
{
    /// <summary>Empty for a brewer who erased their data.</summary>
    public string BrewerEmail => ErasedIdentity.VisibleEmail(Brewer.KeycloakUserId, Brewer.Email);

    public BeerEntryStatus StatusAt(DateTimeOffset now) => Entry.StatusAt(now);

    public OrganizerPaymentStatus PaymentStatusAt(DateTimeOffset now) => Payment?.StatusAt(now) switch
    {
        null => OrganizerPaymentStatus.Free,
        EntryPaymentStatus.Pending => OrganizerPaymentStatus.Pending,
        EntryPaymentStatus.Paid => OrganizerPaymentStatus.Paid,
        EntryPaymentStatus.Expired => OrganizerPaymentStatus.Expired,
        EntryPaymentStatus.Cancelled => OrganizerPaymentStatus.Cancelled,
        EntryPaymentStatus.RefundDue => OrganizerPaymentStatus.RefundDue,
        var other => throw new InvalidOperationException($"Unknown payment status {other}."),
    };
}

/// <summary>The one source of the organizer's list and file, so that they never disagree (FR-339).</summary>
internal sealed class CompetitionRegistrations(OrganizationDbContext dbContext, ICurrentUser currentUser, IStyleCatalog styleCatalog)
{
    /// <summary>Every entry whatever its status, by blind code; null when the competition is not the caller's (FR-344).</summary>
    public async Task<IReadOnlyList<CompetitionRegistration>?> ReadAsync(Guid competitionId, CancellationToken cancellationToken)
    {
        var owned = await dbContext.Competitions
            .AsNoTracking()
            .AnyAsync(c => c.Id == competitionId && c.CreatedByUserId == currentUser.Sub, cancellationToken);
        if (!owned)
        {
            return null;
        }

        var rows = await (
            from entry in dbContext.BeerEntries.AsNoTracking().Include(e => e.Collaborators)
            where entry.CompetitionId == competitionId
            join brewer in dbContext.Participants.AsNoTracking() on entry.ParticipantId equals brewer.Id
            join payment in dbContext.EntryPayments.AsNoTracking() on entry.PaymentId equals payment.Id into payments
            from payment in payments.DefaultIfEmpty()
            join category in dbContext.CompetitionCategories.AsNoTracking() on entry.CompetitionCategoryId equals category.Id into categories
            from category in categories.DefaultIfEmpty()
            select new { entry, brewer, payment, CategoryName = category == null ? null : category.Name })
            .ToListAsync(cancellationToken);
        var styles = await styleCatalog.GetByCodesAsync(
            [.. rows.Select(r => r.entry.StyleCode).Distinct(StringComparer.Ordinal)], cancellationToken);

        return
        [
            .. rows
                .OrderBy(r => r.entry.BlindCode, StringComparer.Ordinal)
                .Select(r => new CompetitionRegistration(
                    r.entry, r.brewer, r.payment, r.CategoryName,
                    styles.TryGetValue(r.entry.StyleCode, out var style) ? style.Name : r.entry.StyleCode)),
        ];
    }
}
