using BirraPoint.Common.Domain;

namespace BirraPoint.Organization.Domain;

/// <summary>An accepted judge of one competition, created only by accepting an application (FR-326); identity lives in Keycloak
/// (Principle VII).</summary>
internal class Judge : Entity
{
    public Guid CompetitionId { get; set; }

    private string _email = string.Empty;

    private string _keycloakUserId = string.Empty;

#pragma warning disable S2292 // A required property is init-only, so a later change must go through the field (Erase).
    /// <summary>COI matching key vs Participant.Email + EntryCollaborator.Email; unique per competition.</summary>
    public required string Email
    {
        get => _email;
        init => _email = value;
    }

    /// <summary>The account that applied: what recognises the judge everywhere, never the email (FR-328).</summary>
    public required string KeycloakUserId
    {
        get => _keycloakUserId;
        init => _keycloakUserId = value;
    }
#pragma warning restore S2292

    public required string DisplayName { get; set; }

    /// <summary>Free text, club vocabulary (e.g. "Certificado", "Reconocido", "Pendiente de
    /// Rango") — not a controlled catalog.</summary>
    public string? BjcpRank { get; set; }

    /// <summary>Stored verbatim; observed formats include `E####`, bare numeric, and the
    /// placeholder `Pte` ("not yet assigned") — never parsed or validated.</summary>
    public string? BjcpId { get; set; }

    /// <summary>Free text; informational only, not cross-checked against this competition's own
    /// CompetitionCategory names.</summary>
    public string? PreferredCategory { get; set; }

    /// <summary>Free-text notes (table-mate requests, availability, aversions); rendered as plain
    /// text only — never interpreted as markup.</summary>
    public string? Preferences { get; set; }

    /// <summary>Health data: only the organizer of the competition reads it (FR-259).</summary>
    public AllergyDeclaration? Allergies { get; private set; }

    /// <summary>The judge's own correction (FR-255).</summary>
    public void SetAllergies(AllergyDeclaration? allergies) => Allergies = allergies;

    /// <summary>The judge an accepted application creates (FR-224).</summary>
    public static Judge FromApplication(JudgeApplication application)
    {
        ArgumentNullException.ThrowIfNull(application);
        var judge = new Judge
        {
            CompetitionId = application.CompetitionId,
            Email = application.Email,
            DisplayName = application.DisplayName,
            KeycloakUserId = application.KeycloakUserId,
        };
        judge.CopyFrom(application);
        return judge;
    }

    /// <summary>Takes the data of a new application of the same account: judges older than the applications have none. What
    /// the application leaves empty keeps its earlier value, except the allergies, which are copied as they are: a cleared
    /// declaration must not come back.</summary>
    public void UpdateFrom(JudgeApplication application)
    {
        ArgumentNullException.ThrowIfNull(application);
        if (!string.Equals(KeycloakUserId, application.KeycloakUserId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The judge belongs to another account.");
        }

        CopyFrom(application);
    }

    /// <summary>Leaves the row that the scores and the seats point to, without the person (FR-349, FR-357).</summary>
    public void Erase()
    {
        _email = ErasedIdentity.NewEmail();
        _keycloakUserId = ErasedIdentity.NewAccountId();
        DisplayName = ErasedIdentity.JudgeName;
        BjcpRank = null;
        BjcpId = null;
        PreferredCategory = null;
        Preferences = null;
        Allergies = null;
    }

    private void CopyFrom(JudgeApplication application)
    {
        DisplayName = application.DisplayName;
        BjcpRank = application.BjcpRank ?? BjcpRank;
        BjcpId = application.BjcpId ?? BjcpId;
        PreferredCategory = application.PreferredCategory ?? PreferredCategory;
        Preferences = application.Preferences ?? Preferences;
        Allergies = application.Allergies;
    }
}
