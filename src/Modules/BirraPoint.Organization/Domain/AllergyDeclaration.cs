namespace BirraPoint.Organization.Domain;

/// <summary>What a judge declares to react to, with the consent that lets it be kept (FR-251, FR-253). No declaration is
/// <c>null</c>, so one without consent cannot exist. Health data: never put it in logs, audit, emails or messages
/// (FR-260).</summary>
internal sealed class AllergyDeclaration
{
    public const int OtherMaxLength = 200;

    public IReadOnlyList<Allergen> Allergens { get; private init; } = [];

    public string? Other { get; private init; }

    public DateTimeOffset ConsentAt { get; private init; }

    public string ConsentVersion { get; private init; } = string.Empty;

    // For EF Core and the factory below.
    private AllergyDeclaration()
    {
    }

    /// <summary>Returns <c>null</c> when nothing is declared, which needs no consent. <paramref name="consentVersion"/> is
    /// <c>null</c> when the consent was not given.</summary>
    public static AllergyDeclaration? Create(
        IEnumerable<Allergen> allergens, string? other, string? consentVersion, DateTimeOffset consentAt)
    {
        ArgumentNullException.ThrowIfNull(allergens);
        Allergen[] declared = [.. allergens.Distinct().Order()];
        var text = string.IsNullOrWhiteSpace(other) ? null : other.Trim();
        if (declared.Length == 0 && text is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(consentVersion))
        {
            throw new ArgumentException("Allergies are health data: they need consent.", nameof(consentVersion));
        }

        if (text?.Length > OtherMaxLength)
        {
            throw new ArgumentException($"The text takes at most {OtherMaxLength} characters.", nameof(other));
        }

        return new AllergyDeclaration
        {
            Allergens = declared,
            Other = text,
            ConsentAt = consentAt,
            ConsentVersion = consentVersion,
        };
    }
}
