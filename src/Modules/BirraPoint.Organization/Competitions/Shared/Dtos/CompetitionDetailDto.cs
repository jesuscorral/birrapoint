using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;

namespace BirraPoint.Organization.Competitions.Shared.Dtos;

/// <summary>Full competition detail wire shape (contracts/rest-api.md §Competitions).</summary>
internal sealed record CompetitionDetailDto(
    Guid Id,
    string Name,
    string Venue,
    DateOnly StartDate,
    DateOnly EndDate,
    string? Description,
    string? LogoUrl,
    int? EntryLimit,
    DateOnly? RegistrationStart,
    DateOnly? RegistrationEnd,
    CompetitionState State,
    string? Slug,
    int? PricePerBeerCents)
{
    public static CompetitionDetailDto FromEntity(Competition competition) => new(
        competition.Id,
        competition.Name,
        competition.Venue,
        competition.StartDate,
        competition.EndDate,
        competition.Description,
        competition.LogoUrl,
        competition.EntryLimit,
        competition.StartRegistration,
        competition.EndRegistration,
        competition.State,
        competition.Slug,
        competition.PricePerBeerCents);
}
