using BirraPoint.Organization.Domain;

namespace BirraPoint.Organization.Entries.Shared;

internal sealed record CategoryResponse(Guid Id, string Name, IReadOnlyList<StyleResponse> Styles);

internal sealed record StyleResponse(string Code, string Name);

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
