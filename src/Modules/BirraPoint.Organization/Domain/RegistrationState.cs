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

internal static class RegistrationStates
{
    /// <summary>Full counts as open: the entry limit is about beers, so judges still apply (FR-215) and a brewer is told
    /// how many places are left.</summary>
    public static bool IsWindowOpen(this RegistrationState state) => state is RegistrationState.Open or RegistrationState.Full;
}
