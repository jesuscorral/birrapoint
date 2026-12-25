using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Competitions.List;

internal sealed class Handler(OrganizationDbContext dbContext, ICurrentUser currentUser)
    : IRequestHandler<Request, IReadOnlyList<CompetitionSummaryDto>>
{
    public async Task<IReadOnlyList<CompetitionSummaryDto>> Handle(
        Request request, CancellationToken cancellationToken) =>
        await dbContext.Competitions
            .AsNoTracking()
            .Where(c => c.CreatedByUserId == currentUser.Sub)
            .OrderByDescending(c => c.CreatedAt)
            .Select(c => new CompetitionSummaryDto(c.Id, c.Name, c.Venue, c.StartDate, c.EndDate, c.State, c.Slug))
            .ToListAsync(cancellationToken);
}
