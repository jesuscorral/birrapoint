namespace BirraPoint.Organization.Domain;

/// <summary>What a judge says about themselves, all optional (FR-215). Kept on the account and copied to each application
/// (FR-216, ADR-0051).</summary>
internal sealed record JudgeData(string? BjcpRank, string? BjcpId, string? PreferredCategory, string? Preferences,
    AllergyDeclaration? Allergies = null);

/// <summary>The account an application is sent from: identity, name and email all come from the token (FR-215).</summary>
internal sealed record ApplicantAccount(string KeycloakUserId, string Email, string DisplayName);
