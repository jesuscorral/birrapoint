using BirraPoint.Organization.Import.Shared.Dtos;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Import.GetJudges;

internal sealed class Handler(OrganizationDbContext dbContext, ICurrentUser currentUser)
    : IRequestHandler<Request, JudgeImportBatchDto?>
{
    public async Task<JudgeImportBatchDto?> Handle(Request request, CancellationToken cancellationToken)
    {
        var competitionExists = await dbContext.Competitions
            .AsNoTracking()
            .AnyAsync(c => c.Id == request.CompetitionId && c.CreatedByUserId == currentUser.Sub, cancellationToken);

        if (!competitionExists)
        {
            return null;
        }

        var batch = await dbContext.JudgeImportBatches
            .AsNoTracking()
            .Include(b => b.Rows)
            .FirstOrDefaultAsync(
                b => b.Id == request.ImportId && b.CompetitionId == request.CompetitionId, cancellationToken);

        return batch is null ? null : JudgeImportBatchDto.FromEntity(batch);
    }
}
