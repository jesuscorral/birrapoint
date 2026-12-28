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
    BeerPaymentResponse? Payment,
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

/// <summary>The payment a beer waits for, was registered with, or whose money has to be returned (FR-305, FR-320).</summary>
internal sealed record BeerPaymentResponse(Guid Id, EntryPaymentStatus Status, DateTimeOffset PayUntil, bool CanContinue);
