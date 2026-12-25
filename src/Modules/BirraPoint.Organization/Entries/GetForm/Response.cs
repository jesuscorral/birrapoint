using BirraPoint.Organization.Domain;

namespace BirraPoint.Organization.Entries.GetForm;

/// <summary>What the registration form needs; it never carries a blind code (FR-245).</summary>
internal sealed record Response(
    string CompetitionName,
    RegistrationState RegistrationState,
    IReadOnlyList<CategoryResponse> Categories,
    int? PlacesLeft,
    int BeersLeft,
    LimitsResponse Limits,
    string ConsentVersion,
    string? Email,
    BrewerResponse Brewer);

internal sealed record CategoryResponse(Guid Id, string Name, IReadOnlyList<StyleResponse> Styles);

internal sealed record StyleResponse(string Code, string Name);

internal sealed record BrewerResponse(string? FullName, string? AcceMemberNumber, DateOnly? DateOfBirth, string? Phone);

/// <summary>Maximum lengths, the collaborators of a beer and the alcohol range, as <see cref="EntryRules"/> defines them (FR-238).</summary>
internal sealed record LimitsResponse(
    int FullName,
    int AcceMemberNumber,
    int Phone,
    int BeerName,
    int Malts,
    int Hops,
    int Yeast,
    int OtherIngredients,
    int EntryInstructions,
    int CollaboratorEmail,
    int CollaboratorsPerBeer,
    decimal AbvMin,
    decimal AbvMax)
{
    public static LimitsResponse Current { get; } = new(
        EntryRules.FullNameMaxLength,
        EntryRules.AcceMemberNumberMaxLength,
        EntryRules.PhoneMaxLength,
        EntryRules.BeerNameMaxLength,
        EntryRules.TextMaxLength,
        EntryRules.TextMaxLength,
        EntryRules.TextMaxLength,
        EntryRules.TextMaxLength,
        EntryRules.TextMaxLength,
        EntryRules.EmailMaxLength,
        EntryRules.MaxCollaboratorsPerBeer,
        EntryRules.MinAbvPercent,
        EntryRules.MaxAbvPercent);
}
