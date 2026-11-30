using BirraPoint.Organization.Judges.Shared.Dtos;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Judges.List;

internal sealed class Handler(OrganizationDbContext dbContext, ICurrentUser currentUser)
    : IRequestHandler<Request, IReadOnlyList<JudgeProfileDto>?>
{
    public async Task<IReadOnlyList<JudgeProfileDto>?> Handle(Request request, CancellationToken cancellationToken)
    {
        var competitionExists = await dbContext.Competitions
            .AsNoTracking()
            .AnyAsync(c => c.Id == request.CompetitionId && c.CreatedByUserId == currentUser.Sub, cancellationToken);

        if (!competitionExists)
        {
            return null;
        }

        return await dbContext.Judges
            .AsNoTracking()
            .Where(j => j.CompetitionId == request.CompetitionId)
            .Join(
                dbContext.Invitations.AsNoTracking(),
                judge => judge.Id,
                invitation => invitation.JudgeId,
                (judge, invitation) => new JudgeProfileDto(
                    judge.Id, judge.Email, judge.DisplayName,
                    judge.BjcpRank, judge.BjcpId, judge.PreferredCategory, judge.Preferences,
                    invitation.Status, invitation.Attempts, invitation.LastError, invitation.SentAt))
            .ToListAsync(cancellationToken);
    }
}
