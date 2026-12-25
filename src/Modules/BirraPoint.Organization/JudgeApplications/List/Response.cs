using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Judges.Shared.Dtos;

namespace BirraPoint.Organization.JudgeApplications.List;

internal sealed record Response(
    Guid Id,
    string DisplayName,
    string Email,
    string? BjcpRank,
    string? BjcpId,
    string? PreferredCategory,
    string? Preferences,
    AllergiesDto? Allergies,
    JudgeApplicationStatus Status,
    DateTimeOffset SubmittedAt,
    DateTimeOffset? DecidedAt);
