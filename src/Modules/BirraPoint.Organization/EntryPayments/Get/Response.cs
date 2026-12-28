using BirraPoint.Organization.Domain;

namespace BirraPoint.Organization.EntryPayments.Get;

/// <summary>A payment as its brewer sees it: nothing of the provider, no blind code (FR-306).</summary>
internal sealed record Response(
    Guid Id,
    string CompetitionName,
    string CompetitionSlug,
    EntryPaymentStatus Status,
    IReadOnlyList<PaidBeer> Beers,
    int PricePerBeerCents,
    long TotalCents,
    string Currency,
    DateTimeOffset PayUntil,
    bool CanContinue);

internal sealed record PaidBeer(Guid Id, string? BeerName);
