using BirraPoint.Contracts.Catalog;
using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Entries.Shared;

/// <summary>Builds the brewer's view of beers of one competition, loaded with their collaborators.</summary>
internal static class EntryViews
{
    public static async Task<IReadOnlyList<EntryResponse>> EntryViewsAsync(
        this OrganizationDbContext dbContext, IStyleCatalog styleCatalog, IEntryTableAssignments tableAssignments,
        Guid competitionId, RegistrationState registration, IReadOnlyList<BeerEntry> entries,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        var categoryIds = entries.Select(e => e.CompetitionCategoryId).OfType<Guid>().Distinct().ToList();
        var categoryNames = await dbContext.CompetitionCategories
            .AsNoTracking()
            .Where(c => categoryIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var styles = await styleCatalog.GetByCodesAsync(
            [.. entries.Select(e => e.StyleCode).Distinct(StringComparer.Ordinal)], cancellationToken);
        var seated = await tableAssignments.GetByEntryAsync(competitionId, [.. entries.Select(e => e.Id)], cancellationToken);
        var paymentIds = entries.Where(e => e.StatusAt(now) == BeerEntryStatus.PendingPayment)
            .Select(e => e.PaymentId).OfType<Guid>().Distinct().ToList();
        var payments = await dbContext.EntryPayments
            .AsNoTracking()
            .Where(p => paymentIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        return
        [
            .. entries.Select(e => new EntryResponse(
                e.Id,
                e.BeerName,
                e.CompetitionCategoryId is { } categoryId ? categoryNames.GetValueOrDefault(categoryId) : null,
                e.StyleCode,
                styles.TryGetValue(e.StyleCode, out var style) ? style.Name : e.StyleCode,
                e.StatusAt(now),
                PaymentOf(e),
                EntryLock.ReasonFor(e.StatusAt(now), registration, seated.ContainsKey(e.Id)),
                e.Version,
                e.AbvPercent,
                e.BrewDate,
                e.BottlingDate,
                e.Malts,
                e.Hops,
                e.Yeast,
                e.OtherIngredients,
                e.EntryInstructions,
                [.. e.Collaborators.Select(c => c.Email).Order(StringComparer.Ordinal)],
                e.SubmittedAt)),
        ];

        PendingPaymentResponse? PaymentOf(BeerEntry entry) =>
            entry.PaymentId is { } id && payments.TryGetValue(id, out var payment)
                ? new PendingPaymentResponse(id, payment.PayUntil, payment.CanContinueAt(now))
                : null;
    }
}
