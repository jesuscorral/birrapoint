namespace BirraPoint.Organization.Import.Shared;

/// <summary>Lightweight projection of this competition's own organizer-defined categories (wizard step 3).</summary>
internal sealed record CategoryCatalogEntry(Guid Id, string Name);
