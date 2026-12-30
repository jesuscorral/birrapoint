using BirraPoint.Organization.Domain;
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
            .Select(j => new JudgeProfileDto(
                j.Id, ErasedIdentity.VisibleEmail(j.KeycloakUserId, j.Email), j.DisplayName, j.BjcpRank, j.BjcpId, j.PreferredCategory,
                j.Preferences, AllergiesDto.From(j.Allergies)))
            .ToListAsync(cancellationToken);
    }
}
