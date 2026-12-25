using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Judges.Shared.Dtos;

namespace BirraPoint.Organization.JudgeApplications.ListMine;

internal sealed record Response(
    Guid Id,
    string CompetitionName,
    string? CompetitionSlug,
    JudgeApplicationStatus Status,
    bool SelectionClosed,
    DateTimeOffset SubmittedAt,
    DateTimeOffset? DecidedAt,
    AllergiesDto? Allergies,
    bool AllergiesEditable);
