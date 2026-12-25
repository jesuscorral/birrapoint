using BirraPoint.Common.Domain;

namespace BirraPoint.Organization.Domain;

/// <summary>Competition-scoped judge profile; identity lives in Keycloak (Principle VII).</summary>
internal class Judge : Entity
{
    private string _email = string.Empty;

    public Guid CompetitionId { get; set; }

    /// <summary>COI matching key vs Participant.Email + EntryCollaborator.Email; unique per competition.</summary>
#pragma warning disable S2292 // A required property is init-only, so a later change must go through the field (ChangeEmail).
    public required string Email
    {
        get => _email;
        init => _email = value;
    }
#pragma warning restore S2292

    /// <summary>Set once provisioned in Keycloak (R-10).</summary>
    public string? KeycloakUserId { get; set; }

    /// <summary>Defaults to the email local-part until first login.</summary>
    public required string DisplayName { get; set; }

    /// <summary>Free text, club vocabulary (e.g. "Certificado", "Reconocido", "Pendiente de
    /// Rango") — not a controlled catalog. Null for judges created via the plain email-list flow
    /// (US14/FR-057).</summary>
    public string? BjcpRank { get; set; }

    /// <summary>Stored verbatim; observed formats include `E####`, bare numeric, and the
    /// placeholder `Pte` ("not yet assigned") — never parsed or validated (US14/FR-057).</summary>
    public string? BjcpId { get; set; }

    /// <summary>Free text; informational only, not cross-checked against this competition's own
    /// CompetitionCategory names (US14/FR-057, spec.md Assumptions).</summary>
    public string? PreferredCategory { get; set; }

    /// <summary>Free-text notes (table-mate requests, availability, aversions); rendered as plain
    /// text only — never interpreted as markup, even when the source cell contains literal
    /// `&lt;br&gt;`-style text (US14/FR-057/R-20).</summary>
    public string? Preferences { get; set; }

    /// <summary>Health data: only the organizer of the competition reads it (FR-259).</summary>
    public AllergyDeclaration? Allergies { get; private set; }

    /// <summary>The judge's own correction (FR-255).</summary>
    public void SetAllergies(AllergyDeclaration? allergies) => Allergies = allergies;

    /// <summary>Corrects the address of a judge who has not logged in yet (FR-082), the only way to change it after
    /// construction. The event goes out through the integration event, so Judging and the Best of Show flags react later.</summary>
    public void ChangeEmail(string email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        _email = email;
        Raise(new JudgeEmailChangedEvent(CompetitionId, Id));
    }

    /// <summary>Ties the judge to the account that is theirs. Which beers they own changes with it (FR-248), so the first
    /// link raises an event; a repeated one does nothing.</summary>
    public void LinkAccount(string keycloakUserId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keycloakUserId);
        if (KeycloakUserId is null)
        {
            KeycloakUserId = keycloakUserId;
            Raise(new JudgeAccountLinked(CompetitionId, Id));
        }
        else if (!string.Equals(KeycloakUserId, keycloakUserId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The judge belongs to another account.");
        }
    }

    /// <summary>Asks for the judge's Keycloak account to be created (R-20). The account is provisioned in the background, after
    /// the registration commits (FR-140).</summary>
    public void RequestAccount() => Raise(new JudgeAccountRequested(CompetitionId, Id));

    /// <summary>The judge an accepted application creates (FR-224). They already have an account, so there is nothing to
    /// provision or invite.</summary>
    public static Judge FromApplication(JudgeApplication application)
    {
        ArgumentNullException.ThrowIfNull(application);
        var judge = new Judge
        {
            CompetitionId = application.CompetitionId,
            Email = application.Email,
            DisplayName = application.DisplayName,
            // A new judge has nothing that could change hands: the decision that creates it computes the flags.
            KeycloakUserId = application.KeycloakUserId,
        };
        judge.CopyFrom(application);
        return judge;
    }

    /// <summary>Ties a judge the organizer had added to the account that applied. What the application leaves empty
    /// keeps its earlier value, except the allergies, which are copied as they are: a cleared declaration must not come
    /// back. A judge of another account is never handed over.</summary>
    public void LinkTo(JudgeApplication application)
    {
        ArgumentNullException.ThrowIfNull(application);
        LinkAccount(application.KeycloakUserId);
        CopyFrom(application);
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
