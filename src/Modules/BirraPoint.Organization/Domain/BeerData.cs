namespace BirraPoint.Organization.Domain;

/// <summary>What a brewer gives about one beer, already trimmed and normalized.</summary>
internal sealed record BeerData(
    string BeerName,
    Guid CategoryId,
    string StyleCode,
    decimal AbvPercent,
    DateOnly? BrewDate,
    DateOnly? BottlingDate,
    string? Malts,
    string? Hops,
    string? Yeast,
    string? OtherIngredients,
    string? EntryInstructions,
    IReadOnlyList<string> CollaboratorEmails);
