namespace BirraPoint.Organization.Import.Shared;

/// <summary>Lightweight catalog projection used for style matching, avoiding a DB dependency in the parser itself.</summary>
internal sealed record StyleCatalogEntry(string Code, string Name);
