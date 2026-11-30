using BirraPoint.Organization.Competitions.Shared.Dtos;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Competitions.Update;

internal sealed class Handler(OrganizationDbContext dbContext, ICurrentUser currentUser)
    : IRequestHandler<Request, CompetitionDetailDto?>
{
    public async Task<CompetitionDetailDto?> Handle(Request request, CancellationToken cancellationToken)
    {
        var competition = await dbContext.Competitions
            .FirstOrDefaultAsync(c => c.Id == request.Id && c.CreatedByUserId == currentUser.Sub, cancellationToken);

        if (competition is null)
        {
            return null;
        }

        competition.Update(new CompetitionDetails(
            request.Name, request.Venue, request.StartDate, request.EndDate, request.Description, request.LogoUrl,
            request.EntryLimit, request.RegistrationStart, request.RegistrationEnd));

        await dbContext.SaveChangesAsync(cancellationToken);

        return CompetitionDetailDto.FromEntity(competition);
    }
}
