namespace BirraPoint.Organization.Domain;

/// <summary>The organizer-editable setup of a competition (the wizard's first step): what <see cref="Competition"/> is
/// created with and what <see cref="Competition.Update"/> replaces.</summary>
internal sealed record CompetitionDetails(
    string Name,
    string Venue,
    DateOnly StartDate,
    DateOnly EndDate,
    string? Description,
    string? LogoUrl,
    int? EntryLimit,
    DateOnly? StartRegistration,
    DateOnly? EndRegistration,
    int? PricePerBeerCents = null);
