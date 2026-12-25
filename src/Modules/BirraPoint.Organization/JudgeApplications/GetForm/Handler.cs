using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.JudgeApplications.Shared;
using BirraPoint.Organization.Judges.Shared.Dtos;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.JudgeApplications.GetForm;

internal sealed class Handler(OrganizationDbContext dbContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        var competition = await dbContext.Competitions
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Slug == request.Slug && c.State != CompetitionState.Draft, cancellationToken);
        if (competition is null)
        {
            return null;
        }

        var sub = currentUser.Sub;
        var selectionClosed = JudgeApplication.SelectionClosed(competition.State);
        var profile = await dbContext.JudgeProfiles
            .AsNoTracking()
            .Where(p => p.KeycloakUserId == sub)
            .Select(p => new ProfileResponse(p.BjcpRank, p.BjcpId, p.PreferredCategory, p.Preferences, AllergiesDto.From(p.Allergies)))
            .SingleOrDefaultAsync(cancellationToken);
        var application = await dbContext.JudgeApplications
            .AsNoTracking()
            .Where(a => a.CompetitionId == competition.Id && a.KeycloakUserId == sub)
            .Select(a => new ApplicationResponse(a.Id, a.Status, selectionClosed, a.SubmittedAt, a.DecidedAt))
            .SingleOrDefaultAsync(cancellationToken);

        var registrationState = await dbContext.RegistrationStateAsync(competition, timeProvider, cancellationToken);

        return new Response(
            competition.Name,
            registrationState,
            registrationState.IsWindowOpen() && application is null or { Status: JudgeApplicationStatus.Withdrawn },
            profile ?? new ProfileResponse(null, null, null, null, null),
            AllergyConsentText.CurrentVersion,
            application);
    }
}
