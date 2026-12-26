using BirraPoint.Common.Domain;

namespace BirraPoint.Organization.Domain;

/// <summary>The judge data of an account, one row per account, which pre-fills the next form (FR-216, ADR-0051).</summary>
internal class JudgeProfile : Entity
{
    // For EF Core only.
    private JudgeProfile()
    {
    }

    public JudgeProfile(string keycloakUserId, JudgeData data)
    {
        ArgumentException.ThrowIfNullOrEmpty(keycloakUserId);
        KeycloakUserId = keycloakUserId;
        Update(data);
    }

    public string KeycloakUserId { get; private set; } = string.Empty;

    public string? BjcpRank { get; private set; }

    public string? BjcpId { get; private set; }

    public string? PreferredCategory { get; private set; }

    public string? Preferences { get; private set; }

    public AllergyDeclaration? Allergies { get; private set; }

    /// <summary>Replaces what the next form starts with (FR-255).</summary>
    public void SetAllergies(AllergyDeclaration? allergies) => Allergies = allergies;

    public void Update(JudgeData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        BjcpRank = data.BjcpRank;
        BjcpId = data.BjcpId;
        PreferredCategory = data.PreferredCategory;
        Preferences = data.Preferences;
        Allergies = data.Allergies;
    }
}
