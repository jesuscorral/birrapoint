using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Judges.Shared.Dtos;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.JudgeApplications.ListMine;

internal sealed class Handler(OrganizationDbContext dbContext, ICurrentUser currentUser)
    : IRequestHandler<Request, IReadOnlyList<Response>>
{
    public async Task<IReadOnlyList<Response>> Handle(Request request, CancellationToken cancellationToken)
    {
        var sub = currentUser.Sub;
        return await (
                from application in dbContext.JudgeApplications.AsNoTracking()
                where application.KeycloakUserId == sub
                join competition in dbContext.Competitions.AsNoTracking() on application.CompetitionId equals competition.Id
                orderby application.SubmittedAt descending, application.Id descending
                select new Response(
                    application.Id,
                    competition.Name,
                    competition.Slug,
                    application.Status,
                    JudgeApplication.SelectionClosed(competition.State),
                    application.SubmittedAt,
                    application.DecidedAt,
                    AllergiesDto.From(application.Allergies),
                    (application.Status == JudgeApplicationStatus.Pending || application.Status == JudgeApplicationStatus.Accepted)
                        && !JudgeApplication.SelectionClosed(competition.State)))
            .ToListAsync(cancellationToken);
    }
}
