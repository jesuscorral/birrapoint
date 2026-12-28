using BirraPoint.Organization.Domain;

namespace BirraPoint.Organization.PublicCompetitions.GetBySlug;

/// <summary>Anonymous wire shape: exactly the fields of FR-188 and the price (FR-292), no id and no person or entry data (FR-190).</summary>
internal sealed record Response(
    string Slug,
    string Name,
    string Venue,
    DateOnly StartDate,
    DateOnly EndDate,
    string? LogoUrl,
    DateOnly? RegistrationStart,
    DateOnly? RegistrationEnd,
    RegistrationState RegistrationState,
    string? Description,
    IReadOnlyList<CategoryResponse> Categories,
    int? EntryLimit,
    int? PricePerBeerCents);

internal sealed record CategoryResponse(string Name, IReadOnlyList<StyleResponse> Styles);

internal sealed record StyleResponse(string Code, string Name);
