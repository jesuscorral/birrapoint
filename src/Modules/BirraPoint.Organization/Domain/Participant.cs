using BirraPoint.Common.Domain;

namespace BirraPoint.Organization.Domain;

/// <summary>Brewer — never exposed to judges (BR-01/FR-019).</summary>
internal class Participant : Entity
{
    public Guid CompetitionId { get; set; }

    public required string Name { get; set; }

    private string _email = string.Empty;

    private string _keycloakUserId = string.Empty;

    /// <summary>Where the results go; unique per competition.</summary>
#pragma warning disable S2292 // A required property is init-only, so a later change must go through the field (ChangeEmail).
    public required string Email
    {
        get => _email;
        init => _email = value;
    }
#pragma warning restore S2292

    /// <summary>ACCE club membership number; stored as text to preserve the
    /// organizer's own formatting rather than round-tripping through a numeric type.</summary>
    public string? AcceMemberNumber { get; set; }

    public DateOnly? DateOfBirth { get; set; }

    public string? Phone { get; set; }

    /// <summary>The account that registered: what recognises the participant (FR-335) and what judges are compared by (FR-248).</summary>
#pragma warning disable S2292 // As the address: only Erase changes it.
    public required string KeycloakUserId
    {
        get => _keycloakUserId;
        init => _keycloakUserId = value;
    }
#pragma warning restore S2292

    /// <summary>When the privacy text was accepted, and which version of it (FR-239).</summary>
    public DateTimeOffset? ConsentAt { get; private set; }

    public string? ConsentVersion { get; private set; }

    /// <summary>The participant of the account's first form in the competition.</summary>
    public static Participant ForAccount(Guid competitionId, string keycloakUserId, string email) =>
        new() { CompetitionId = competitionId, Name = string.Empty, Email = email, KeycloakUserId = keycloakUserId };

    /// <summary>Follows a changed account address (FR-236).</summary>
    public void ChangeEmail(string email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        _email = email;
    }

    /// <summary>Copies a registration form onto this competition's participant (FR-246).</summary>
    public void RecordRegistration(BrewerDetails details, DateTimeOffset consentAt, string consentVersion)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentException.ThrowIfNullOrWhiteSpace(consentVersion);

        Name = details.FullName;
        AcceMemberNumber = details.AcceMemberNumber;
        DateOfBirth = details.DateOfBirth;
        Phone = details.Phone;
        ConsentAt = consentAt;
        ConsentVersion = consentVersion;
    }

    /// <summary>Leaves the row that the beers and the payments point to, without the person (FR-349, FR-357).</summary>
    public void Erase()
    {
        _email = ErasedIdentity.NewEmail();
        _keycloakUserId = ErasedIdentity.NewAccountId();
        Name = ErasedIdentity.ParticipantName;
        AcceMemberNumber = null;
        DateOfBirth = null;
        Phone = null;
        ConsentAt = null;
        ConsentVersion = null;
    }

    /// <summary>Asks for the confirmation of the beers of a form, once they are registered (FR-244, FR-293).</summary>
    public void ConfirmBeers(Guid submissionId) => Raise(new BeerEntriesRegistered(Id, submissionId));
}
