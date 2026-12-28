using BirraPoint.Common.Domain;

namespace BirraPoint.Organization.Domain;

/// <summary>Brewer — never exposed to judges (BR-01/FR-019).</summary>
internal class Participant : Entity
{
    public Guid CompetitionId { get; set; }

    public required string Name { get; set; }

    private string _email = string.Empty;

    /// <summary>COI matching key (FR-017); unique per competition.</summary>
#pragma warning disable S2292 // A required property is init-only, so a later change must go through the field (ChangeEmail).
    public required string Email
    {
        get => _email;
        init => _email = value;
    }
#pragma warning restore S2292

    /// <summary>ACCE club membership number (import-file.md); stored as text to preserve the
    /// organizer's own formatting rather than round-tripping through a numeric type.</summary>
    public string? AcceMemberNumber { get; set; }

    public DateOnly? DateOfBirth { get; set; }

    public string? Phone { get; set; }

    /// <summary>The account that registered; null for imported participants (FR-247).</summary>
    public string? KeycloakUserId { get; private set; }

    /// <summary>When the privacy text was accepted, and which version of it (FR-239).</summary>
    public DateTimeOffset? ConsentAt { get; private set; }

    public string? ConsentVersion { get; private set; }

    /// <summary>A participant created by the account's own first form: nothing of theirs changes hands.</summary>
    public static Participant ForAccount(Guid competitionId, string keycloakUserId, string email) =>
        new() { CompetitionId = competitionId, Name = string.Empty, Email = email, KeycloakUserId = keycloakUserId };

    /// <summary>Follows a changed account address (FR-236). Judges are matched against it (FR-248).</summary>
    public void ChangeEmail(string email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        _email = email;
        Raise(new ParticipantOwnershipChanged(CompetitionId, KeycloakUserId, email));
    }

    /// <summary>Copies a registration form onto this competition's participant, linking it to the account that sent it
    /// (FR-246, FR-247).</summary>
    public void RecordRegistration(
        string keycloakUserId, BrewerDetails details, DateTimeOffset consentAt, string consentVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keycloakUserId);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentException.ThrowIfNullOrWhiteSpace(consentVersion);

        // Linking an imported participant changes whose its beers are (FR-248).
        if (KeycloakUserId is null)
        {
            Raise(new ParticipantOwnershipChanged(CompetitionId, keycloakUserId, Email));
        }

        KeycloakUserId = keycloakUserId;
        Name = details.FullName;
        AcceMemberNumber = details.AcceMemberNumber;
        DateOfBirth = details.DateOfBirth;
        Phone = details.Phone;
        ConsentAt = consentAt;
        ConsentVersion = consentVersion;
    }

    /// <summary>Asks for the confirmation of the beers of a form, once they are registered (FR-244, FR-293).</summary>
    public void ConfirmBeers(Guid submissionId) => Raise(new BeerEntriesRegistered(Id, submissionId));
}
