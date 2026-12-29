using BirraPoint.Organization.Persistence;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Entries.Shared;

/// <summary>The categories and styles a competition offers now.</summary>
internal sealed class OfferedStyles(ILookup<Guid, string> stylesByCategory)
{
    public bool Offers(Guid? categoryId, string styleCode) =>
        categoryId is { } id && stylesByCategory[id].Contains(styleCode, StringComparer.Ordinal);

    /// <summary>The refusal of a beer's category or style, if any, keyed under <paramref name="prefix"/>.</summary>
    public IEnumerable<ValidationFailure> Check(IBeerFields beer, string prefix)
    {
        var categoryId = beer.CategoryId!.Value;
        if (!stylesByCategory.Contains(categoryId))
        {
            yield return new ValidationFailure(prefix + "CategoryId", "This category is no longer offered.");
        }
        else if (!stylesByCategory[categoryId].Contains(beer.StyleCode, StringComparer.Ordinal))
        {
            yield return new ValidationFailure(prefix + "StyleCode", "This style is not allowed in the category.");
        }
    }
}

internal static class OfferedStylesReader
{
    public static async Task<OfferedStyles> OfferedStylesAsync(
        this OrganizationDbContext dbContext, Guid competitionId, CancellationToken cancellationToken) =>
        new((await dbContext.CompetitionCategoryStyles
                .AsNoTracking()
                .Where(s => s.CompetitionId == competitionId)
                .Select(s => new { s.CompetitionCategoryId, s.StyleCode })
                .ToListAsync(cancellationToken))
            .ToLookup(s => s.CompetitionCategoryId, s => s.StyleCode));
}
