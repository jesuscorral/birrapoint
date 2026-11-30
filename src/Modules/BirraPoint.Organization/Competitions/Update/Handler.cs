using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Competitions.Shared.Dtos;
using BirraPoint.Organization.Errors;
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

        if (competition.State is not (CompetitionState.Draft or CompetitionState.Active))
        {
            throw new OrganizationException(
                OrganizationError.InvalidStateTransition,
                $"Competition cannot be edited while in state {competition.State}.");
        }

        competition.Name = request.Name;
        competition.Venue = request.Venue;
        competition.StartDate = request.StartDate;
        competition.EndDate = request.EndDate;
        competition.Description = request.Description;
        competition.LogoUrl = request.LogoUrl;
        competition.EntryLimit = request.EntryLimit;
        competition.StartRegistration = request.RegistrationStart;
        competition.EndRegistration = request.RegistrationEnd;

        await dbContext.SaveChangesAsync(cancellationToken);

        return CompetitionDetailDto.FromEntity(competition);
    }
}
