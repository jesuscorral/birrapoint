using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Entries.Shared;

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
    int? PricePerBeerCents,
    bool PaymentsPaused,
    BrewerResponse Brewer);

internal sealed record BrewerResponse(string? FullName, string? AcceMemberNumber, DateOnly? DateOfBirth, string? Phone);
