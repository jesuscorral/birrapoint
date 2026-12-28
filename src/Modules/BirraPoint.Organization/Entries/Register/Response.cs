using System.Text.Json.Serialization;
using BirraPoint.Organization.Domain;

namespace BirraPoint.Organization.Entries.Register;

/// <summary>The beers of one form; never a blind code (FR-245). <paramref name="Replayed"/> tells the endpoint the form
/// had already been registered.</summary>
internal sealed record Response(
    IReadOnlyList<RegisteredEntry> Entries, RegisteredPayment? Payment, [property: JsonIgnore] bool Replayed);

/// <summary>Where the beers are paid; the address is null once they no longer can be.</summary>
internal sealed record RegisteredPayment(Guid Id, string? CheckoutUrl);

internal sealed record RegisteredEntry(Guid Id, string? BeerName, BeerEntryStatus Status);
