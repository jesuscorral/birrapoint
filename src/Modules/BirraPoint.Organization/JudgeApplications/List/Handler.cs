using BirraPoint.Organization.Judges.Shared.Dtos;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.JudgeApplications.List;

internal sealed class Handler(OrganizationDbContext dbContext, ICurrentUser currentUser)
    : IRequestHandler<Request, IReadOnlyList<Response>?>
{
    public async Task<IReadOnlyList<Response>?> Handle(Request request, CancellationToken cancellationToken)
    {
        var owned = await dbContext.Competitions
            .AsNoTracking()
            .AnyAsync(c => c.Id == request.CompetitionId && c.CreatedByUserId == currentUser.Sub, cancellationToken);
        if (!owned)
        {
            return null;
        }

        return await dbContext.JudgeApplications
            .AsNoTracking()
            .Where(a => a.CompetitionId == request.CompetitionId)
            .OrderBy(a => a.DisplayName)
            .ThenBy(a => a.Id)
            .Select(a => new Response(
                a.Id, a.DisplayName, a.Email, a.BjcpRank, a.BjcpId, a.PreferredCategory, a.Preferences,
                AllergiesDto.From(a.Allergies),
                a.Status, a.SubmittedAt, a.DecidedAt))
            .ToListAsync(cancellationToken);
    }
}
