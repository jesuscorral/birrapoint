using BirraPoint.Organization.Domain;

namespace BirraPoint.Organization.Judges.Shared.Dtos;

/// <summary>A declaration as answered to its judge and to the organizer, and to nobody else (FR-259). The consent record
/// stays in the database.</summary>
internal sealed record AllergiesDto(IReadOnlyList<Allergen> Allergens, string? Other)
{
    public static AllergiesDto? From(AllergyDeclaration? declaration) =>
        declaration is null ? null : new AllergiesDto(declaration.Allergens, declaration.Other);
}
