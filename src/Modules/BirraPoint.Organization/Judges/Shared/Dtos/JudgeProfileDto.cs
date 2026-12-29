namespace BirraPoint.Organization.Judges.Shared.Dtos;

/// <summary>An accepted judge as the organizer sees them.</summary>
internal sealed record JudgeProfileDto(
    Guid Id,
    string Email,
    string DisplayName,
    string? BjcpRank,
    string? BjcpId,
    string? PreferredCategory,
    string? Preferences,
    AllergiesDto? Allergies);
