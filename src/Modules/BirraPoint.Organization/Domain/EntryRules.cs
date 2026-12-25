using System.Text.RegularExpressions;

namespace BirraPoint.Organization.Domain;

/// <summary>The limits of an entry and of its brewer (FR-238): those of the import file contract, defined once for the
/// import, the registration form and the answer that tells the form what they are.</summary>
internal static class EntryRules
{
    public const int FullNameMaxLength = 200;
    public const int EmailMaxLength = 320;
    public const int AcceMemberNumberMaxLength = 50;
    public const int PhoneMaxLength = 30;
    public const int BeerNameMaxLength = 200;
    public const int TextMaxLength = 1000;
    public const decimal MinAbvPercent = 0m;
    public const decimal MaxAbvPercent = 99.99m;

    /// <summary>FR-237: beers in one form, and beers one brewer may have in one competition.</summary>
    public const int MaxBeersPerForm = 10;

    public const int MaxBeersPerBrewer = 10;

    public const int MaxCollaboratorsPerBeer = 5;

    private static readonly Regex EmailPattern = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    public static bool IsWellFormedEmail(string email) => EmailPattern.IsMatch(email);

    /// <summary>Trimmed, lower-cased collaborator addresses, without blanks, repeats or any of the brewer's own.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase",
        Justification = "E-mail addresses are stored and shown lower-cased.")]
    public static IReadOnlyList<string> NormalizeCollaborators(IEnumerable<string?>? emails, IEnumerable<string?> ownEmails)
    {
        var own = ownEmails.OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        return
        [
            .. (emails ?? [])
                .Select(email => email?.Trim().ToLowerInvariant())
                .OfType<string>()
                .Where(email => email.Length > 0 && !own.Contains(email))
                .Distinct(StringComparer.Ordinal),
        ];
    }
}
