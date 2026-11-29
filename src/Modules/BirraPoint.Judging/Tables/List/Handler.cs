using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Persistence;
using BirraPoint.Judging.Tables.Shared;
using BirraPoint.Judging.Tables.Shared.Dtos;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Tables.List;

internal sealed class Handler(JudgingDbContext dbContext, ICurrentUser currentUser, ICompetitionAccess competitionAccess, TableProjector tableProjector)
    : IRequestHandler<Request, IReadOnlyList<TableDto>?>
{
    public async Task<IReadOnlyList<TableDto>?> Handle(Request request, CancellationToken cancellationToken)
    {
        if (await competitionAccess.GetOwnedAsync(request.CompetitionId, currentUser.Sub, cancellationToken) is null)
        {
            return null;
        }

        var tableIds = await dbContext.TastingTables
            .AsNoTracking()
            .Where(t => t.CompetitionId == request.CompetitionId)
            .OrderBy(t => t.Name)
            .Select(t => t.Id)
            .ToListAsync(cancellationToken);

        return await tableProjector.ProjectManyAsync(tableIds, cancellationToken);
    }
}
