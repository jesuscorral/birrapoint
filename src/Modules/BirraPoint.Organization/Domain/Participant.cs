using BirraPoint.Common.Domain;

namespace BirraPoint.Organization.Domain;

/// <summary>Brewer — never exposed to judges (BR-01/FR-019).</summary>
internal class Participant : Entity
{
    public Guid CompetitionId { get; set; }

    public required string Name { get; set; }

    /// <summary>COI matching key (FR-017); unique per competition.</summary>
    public required string Email { get; set; }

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

    /// <summary>Copies a registration form onto this competition's participant, linking it to the account that sent it
    /// (FR-246, FR-247) and asking for the confirmation of its beers (FR-244).</summary>
    public void RecordRegistration(
        string keycloakUserId, BrewerDetails details, DateTimeOffset consentAt, string consentVersion, Guid submissionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keycloakUserId);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentException.ThrowIfNullOrWhiteSpace(consentVersion);

        KeycloakUserId = keycloakUserId;
        Name = details.FullName;
        AcceMemberNumber = details.AcceMemberNumber;
        DateOfBirth = details.DateOfBirth;
        Phone = details.Phone;
        ConsentAt = consentAt;
        ConsentVersion = consentVersion;
        Raise(new BeerEntriesRegistered(Id, submissionId));
    }
}
