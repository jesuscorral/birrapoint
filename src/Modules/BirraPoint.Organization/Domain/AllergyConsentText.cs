namespace BirraPoint.Organization.Domain;

/// <summary>The text a judge accepts to declare allergies, which are health data (FR-253). The text itself lives in the
/// PWA; this is the version it must send, so both change together. Provisional until the final legal text exists.</summary>
internal static class AllergyConsentText
{
    public const string CurrentVersion = "provisional-1";
}
