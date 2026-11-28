using System.Text.Json;
using BirraPoint.Catalog.Persistence;
using BirraPoint.Common.Persistence;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Catalog.Styles.Get;

internal sealed class Handler(CatalogDbContext dbContext) : IRequestHandler<Request, Response?>
{
    // Mirrors BjcpStyleCatalogLoader's PropertyNameCaseInsensitive convention for parsing the
    // catalog's JSON shape.
    private static readonly JsonSerializerOptions DescriptionJsonOptions = new() { PropertyNameCaseInsensitive = true };

    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        // Case-insensitive code match (e.g. "21a" finds "21A"), evaluated in PostgreSQL.
        var codePattern = LikePattern.Escape(request.Code);
        var style = await dbContext.BjcpStyles
            .AsNoTracking()
            .Where(s => EF.Functions.ILike(s.Code, codePattern, LikePattern.EscapeCharacter))
            .Select(s => new
            {
                s.Code,
                s.Name,
                s.CategoryNumber,
                s.CategoryName,
                VitalStatistics = new VitalStatistics(
                    s.OGLow, s.OGHigh,
                    s.FGLow, s.FGHigh,
                    s.IBULow, s.IBUHigh,
                    s.SRMLow, s.SRMHigh,
                    s.ABVLow, s.ABVHigh),
                s.DescriptionJson,
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (style is null)
        {
            return null;
        }

        var description = JsonSerializer.Deserialize<Description>(style.DescriptionJson, DescriptionJsonOptions)
            ?? throw new InvalidOperationException($"BjcpStyle '{style.Code}' has an unparsable DescriptionJson.");

        return new Response(style.Code, style.Name, style.CategoryNumber, style.CategoryName, style.VitalStatistics, description);
    }
}
