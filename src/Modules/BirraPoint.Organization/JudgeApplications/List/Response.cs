using BirraPoint.Organization.Domain;

namespace BirraPoint.Organization.JudgeApplications.List;

internal sealed record Response(
    Guid Id,
    string DisplayName,
    string Email,
    string? BjcpRank,
    string? BjcpId,
    string? PreferredCategory,
    string? Preferences,
    JudgeApplicationStatus Status,
    DateTimeOffset SubmittedAt,
    DateTimeOffset? DecidedAt);
