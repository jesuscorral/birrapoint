using BirraPoint.Organization.Competitions.Shared.Dtos;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Competitions.Get;

internal sealed class Handler(OrganizationDbContext dbContext, ICurrentUser currentUser)
    : IRequestHandler<Request, CompetitionDetailDto?>
{
    public async Task<CompetitionDetailDto?> Handle(Request request, CancellationToken cancellationToken)
    {
        return await dbContext.Competitions
            .AsNoTracking()
            .Where(c => c.Id == request.Id && c.CreatedByUserId == currentUser.Sub)
            .Select(c => new CompetitionDetailDto(
                c.Id,
                c.Name,
                c.Venue,
                c.StartDate,
                c.EndDate,
                c.Description,
                c.LogoUrl,
                c.EntryLimit,
                c.StartRegistration,
                c.EndRegistration,
                c.State,
                c.Slug,
                c.PricePerBeerCents))
            .FirstOrDefaultAsync(cancellationToken);
    }
}
