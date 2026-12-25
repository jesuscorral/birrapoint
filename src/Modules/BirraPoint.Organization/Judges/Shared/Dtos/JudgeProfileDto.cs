using BirraPoint.Organization.Domain;

namespace BirraPoint.Organization.Judges.Shared.Dtos;

/// <summary>BjcpRank/BjcpId/PreferredCategory/Preferences (US14/FR-057) are null for judges
/// created via the plain email-list flow (RegisterJudges), which doesn't collect them. A judge who applied has no invitation: a null status (FR-224).</summary>
internal sealed record JudgeProfileDto(
    Guid Id,
    string Email,
    string DisplayName,
    string? BjcpRank,
    string? BjcpId,
    string? PreferredCategory,
    string? Preferences,
    AllergiesDto? Allergies,
    InvitationStatus? InvitationStatus,
    int Attempts,
    string? LastError,
    DateTimeOffset? SentAt);
