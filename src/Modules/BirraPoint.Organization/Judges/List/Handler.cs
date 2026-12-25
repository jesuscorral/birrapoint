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

        // Left join: a judge who applied has no invitation (FR-224).
        return await (
                from judge in dbContext.Judges.AsNoTracking()
                where judge.CompetitionId == request.CompetitionId
                join invitation in dbContext.Invitations.AsNoTracking() on judge.Id equals invitation.JudgeId into invitations
                from invitation in invitations.DefaultIfEmpty()
                select new JudgeProfileDto(
                    judge.Id, judge.Email, judge.DisplayName,
                    judge.BjcpRank, judge.BjcpId, judge.PreferredCategory, judge.Preferences,
                    AllergiesDto.From(judge.Allergies),
                    invitation == null ? null : invitation.Status,
                    invitation == null ? 0 : invitation.Attempts,
                    invitation == null ? null : invitation.LastError,
                    invitation == null ? null : invitation.SentAt))
            .ToListAsync(cancellationToken);
    }
}
