using System.Globalization;
using System.Text;

namespace BirraPoint.Organization.Domain;

/// <summary>The public, readable identifier of a published competition, derived from its name (FR-184).</summary>
internal static class CompetitionSlug
{
    /// <summary>Longest text taken from the name; the column leaves room for the number of a repeated one.</summary>
    private const int MaxTextLength = 80;

    /// <summary>Used when the name has no usable character.</summary>
    private const string Fallback = "concurso";

    /// <summary>The name without accents, in lower case, with every other run of characters as a single hyphen.</summary>
    public static string FromName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var slug = new StringBuilder(MaxTextLength);
        var separate = false;
        foreach (var character in name.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (!char.IsAsciiLetterOrDigit(character))
            {
                separate = slug.Length > 0;
                continue;
            }

            if (slug.Length + (separate ? 2 : 1) > MaxTextLength)
            {
                break;
            }

            if (separate)
            {
                slug.Append('-');
                separate = false;
            }

            slug.Append(char.ToLowerInvariant(character));
        }

        return slug.Length == 0 ? Fallback : slug.ToString();
    }

    /// <summary><paramref name="slug"/>, or the first of <c>slug-2</c>, <c>slug-3</c>… that is not taken.</summary>
    public static string FirstFree(string slug, IReadOnlySet<string> taken)
    {
        ArgumentNullException.ThrowIfNull(slug);
        ArgumentNullException.ThrowIfNull(taken);

        if (!taken.Contains(slug))
        {
            return slug;
        }

        var number = 2;
        while (taken.Contains(Numbered(slug, number)))
        {
            number++;
        }

        return Numbered(slug, number);
    }

    private static string Numbered(string slug, int number) => string.Create(CultureInfo.InvariantCulture, $"{slug}-{number}");
}
