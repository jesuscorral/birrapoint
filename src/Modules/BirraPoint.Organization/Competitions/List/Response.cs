using BirraPoint.Contracts.Organization;

namespace BirraPoint.Organization.Competitions.List;

/// <summary>Summary wire shape for the organizer's own competitions list (contracts/rest-api.md §Competitions).</summary>
internal sealed record CompetitionSummaryDto(
    Guid Id, string Name, string Venue, DateOnly StartDate, DateOnly EndDate, CompetitionState State, string? Slug);
