namespace BirraPoint.Organization.Domain;

/// <summary>Whether a published competition takes registrations (FR-189). Computed when read, never stored. Declared in
/// the order the public listing shows them.</summary>
internal enum RegistrationState
{
    Open,
    Upcoming,
    Full,
    Closed,
}
