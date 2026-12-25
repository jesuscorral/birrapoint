using System.Text.Json.Serialization;
using BirraPoint.Organization.Domain;

namespace BirraPoint.Organization.Entries.Register;

/// <summary>The beers of one form; never a blind code (FR-245). <paramref name="Replayed"/> tells the endpoint the form
/// had already been registered.</summary>
internal sealed record Response(IReadOnlyList<RegisteredEntry> Entries, [property: JsonIgnore] bool Replayed);

internal sealed record RegisteredEntry(Guid Id, string? BeerName, BeerEntryStatus Status);
