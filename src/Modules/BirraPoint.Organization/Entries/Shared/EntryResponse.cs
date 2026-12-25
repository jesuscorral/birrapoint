using BirraPoint.Organization.Domain;

namespace BirraPoint.Organization.Entries.Shared;

/// <summary>A beer as its brewer sees it: never a blind code, a table or the Best of Show mark (FR-265).</summary>
internal sealed record EntryResponse(
    Guid Id,
    string? BeerName,
    string? CategoryName,
    string StyleCode,
    string StyleName,
    BeerEntryStatus Status,
    string? LockedReason,
    int Version,
    decimal AbvPercent,
    DateOnly? BrewDate,
    DateOnly? BottlingDate,
    string? Malts,
    string? Hops,
    string? Yeast,
    string? OtherIngredients,
    string? EntryInstructions,
    IReadOnlyList<string> CollaboratorEmails,
    DateTimeOffset SubmittedAt);
