using BirraPoint.Common.Domain;

namespace BirraPoint.Organization.Domain;

/// <summary>One row per account: the details that pre-fill the next registration form (FR-246, ADR-0051). Changing it
/// never changes the copy a competition already holds.</summary>
internal class BrewerProfile : Entity
{
    // For EF Core only.
    private BrewerProfile()
    {
    }

    public BrewerProfile(string keycloakUserId, BrewerDetails details)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keycloakUserId);
        KeycloakUserId = keycloakUserId;
        Update(details);
    }

    public string KeycloakUserId { get; private set; } = string.Empty;

    public string FullName { get; private set; } = string.Empty;

    public string? AcceMemberNumber { get; private set; }

    public DateOnly? DateOfBirth { get; private set; }

    public string? Phone { get; private set; }

    public void Update(BrewerDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        FullName = details.FullName;
        AcceMemberNumber = details.AcceMemberNumber;
        DateOfBirth = details.DateOfBirth;
        Phone = details.Phone;
    }
}
