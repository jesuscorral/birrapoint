using BirraPoint.Organization.Domain;

namespace BirraPoint.Organization.JudgeApplications.ListMine;

internal sealed record Response(
    Guid Id,
    string CompetitionName,
    string? CompetitionSlug,
    JudgeApplicationStatus Status,
    bool SelectionClosed,
    DateTimeOffset SubmittedAt,
    DateTimeOffset? DecidedAt);
