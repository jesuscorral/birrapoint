using BirraPoint.Organization.Domain;

namespace BirraPoint.Organization.Import.Shared;

/// <summary>The email rule shared by the beer and judge imports: parsing and inline row edits must agree.</summary>
internal static class ImportEmail
{
    internal const int MaxLength = EntryRules.EmailMaxLength;

    internal static bool IsWellFormed(string email) => EntryRules.IsWellFormedEmail(email);
}
