using BirraPoint.Organization.Domain;

namespace BirraPoint.Organization.Entries.Shared;

internal static class BeerInput
{
    /// <summary>The validated fields as they are stored: trimmed, blanks as null, collaborators normalized.</summary>
    public static BeerData From(IBeerFields beer, IEnumerable<string?> ownEmails) => new(
        beer.BeerName!.Trim(),
        beer.CategoryId!.Value,
        beer.StyleCode!,
        beer.AbvPercent!.Value,
        beer.BrewDate,
        beer.BottlingDate,
        Optional(beer.Malts),
        Optional(beer.Hops),
        Optional(beer.Yeast),
        Optional(beer.OtherIngredients),
        Optional(beer.EntryInstructions),
        EntryRules.NormalizeCollaborators(beer.CollaboratorEmails, ownEmails));

    private static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
