namespace BirraPoint.Catalog.Styles.Get;

/// <summary>Nested `vitalStatistics` shape (contracts/rest-api.md, Catalog, FR-049).</summary>
internal sealed record VitalStatistics(
    decimal? OgLow, decimal? OgHigh,
    decimal? FgLow, decimal? FgHigh,
    int? IbuLow, int? IbuHigh,
    decimal? SrmLow, decimal? SrmHigh,
    decimal? AbvLow, decimal? AbvHigh);

internal sealed record Description(
    string OverallImpression,
    string Aroma,
    string Appearance,
    string Flavor,
    string Mouthfeel,
    string Comments,
    string History,
    string CharacteristicIngredients,
    string StyleComparison,
    string? EntryInstructions,
    IReadOnlyList<string> CommercialExamples,
    IReadOnlyList<string> Tags);

/// <summary>Full BJCP 2021 style detail for the judge-facing evaluation-sheet reference panel
/// (contracts/rest-api.md, Catalog, FR-049). No entrant/anonymity concern: the BJCP catalog is
/// public reference data, not competition-specific.</summary>
internal sealed record Response(
    string Code,
    string Name,
    string CategoryNumber,
    string CategoryName,
    VitalStatistics VitalStatistics,
    Description Description);
