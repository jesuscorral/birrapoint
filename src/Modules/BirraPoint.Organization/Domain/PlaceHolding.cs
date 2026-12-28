using System.Linq.Expressions;

namespace BirraPoint.Organization.Domain;

/// <summary>The one rule for which beers hold a place (FR-299): registered, or waiting for payment within its time limit.
/// It decides the entry limit, the beers of a brewer, the categories in use and whether the price is fixed. Anything that
/// works with beers as such (tables, conflicts, results) looks for registered ones only (FR-301).</summary>
internal static class PlaceHolding
{
    public static Expression<Func<BeerEntry, bool>> At(DateTimeOffset now) =>
        entry => entry.Status == BeerEntryStatus.Registered
            || (entry.Status == BeerEntryStatus.PendingPayment && entry.ReservedUntil > now);
}
