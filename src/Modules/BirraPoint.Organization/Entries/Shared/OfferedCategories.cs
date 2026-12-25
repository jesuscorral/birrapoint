using BirraPoint.Contracts.Catalog;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Entries.Shared;

internal static class OfferedCategories
{
    /// <summary>The categories a beer can be put in, in the organizer's order: those with at least one style.</summary>
    public static async Task<IReadOnlyList<CategoryResponse>> CategoryOptionsAsync(
        this OrganizationDbContext dbContext, IStyleCatalog styleCatalog, Guid competitionId,
        CancellationToken cancellationToken)
    {
        var categories = await dbContext.CompetitionCategories
            .AsNoTracking()
            .Where(category => category.CompetitionId == competitionId && category.Styles.Any())
            .OrderBy(category => category.DisplayOrder)
            .Select(category => new
            {
                category.Id,
                category.Name,
                StyleCodes = category.Styles.OrderBy(s => s.StyleCode).Select(s => s.StyleCode).ToList(),
            })
            .ToListAsync(cancellationToken);

        var styles = await styleCatalog.GetByCodesAsync(
            [.. categories.SelectMany(c => c.StyleCodes)], cancellationToken);

        return
        [
            .. categories.Select(category => new CategoryResponse(
                category.Id,
                category.Name,
                [.. category.StyleCodes.Select(code => new StyleResponse(code, styles.TryGetValue(code, out var style) ? style.Name : code))])),
        ];
    }
}
