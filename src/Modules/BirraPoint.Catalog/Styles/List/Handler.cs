using System.Globalization;
using BirraPoint.Catalog.Persistence;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Catalog.Styles.List;

internal sealed class Handler(CatalogDbContext dbContext) : IRequestHandler<Request, IReadOnlyList<Response>>
{
    public async Task<IReadOnlyList<Response>> Handle(Request request, CancellationToken cancellationToken)
    {
        var styles = await dbContext.BjcpStyles
            .AsNoTracking()
            .Select(style => new Response(style.Code, style.Name, style.CategoryNumber, style.CategoryName))
            .ToListAsync(cancellationToken);

        return styles
            .OrderBy(style => int.TryParse(style.CategoryNumber, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : int.MaxValue)
            .ThenBy(style => style.CategoryNumber, StringComparer.Ordinal)
            .ThenBy(style => style.Code, StringComparer.Ordinal)
            .ToList();
    }
}
