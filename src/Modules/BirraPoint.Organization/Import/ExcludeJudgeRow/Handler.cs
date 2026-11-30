using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Import.Shared.Dtos;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Import.ExcludeJudgeRow;

internal sealed class Handler(OrganizationDbContext dbContext, ICurrentUser currentUser)
    : IRequestHandler<Request, JudgeImportRowDto?>
{
    public async Task<JudgeImportRowDto?> Handle(Request request, CancellationToken cancellationToken)
    {
        var competitionExists = await dbContext.Competitions
            .AnyAsync(c => c.Id == request.CompetitionId && c.CreatedByUserId == currentUser.Sub, cancellationToken);

        if (!competitionExists)
        {
            return null;
        }

        var batchExists = await dbContext.JudgeImportBatches
            .AnyAsync(b => b.Id == request.ImportId && b.CompetitionId == request.CompetitionId, cancellationToken);

        if (!batchExists)
        {
            return null;
        }

        var row = await dbContext.JudgeImportRows
            .FirstOrDefaultAsync(r => r.JudgeImportBatchId == request.ImportId && r.RowNumber == request.RowNumber, cancellationToken);

        if (row is null)
        {
            return null;
        }

        row.Status = JudgeImportRowStatus.Excluded;
        row.ErrorMessage = null;

        await dbContext.SaveChangesAsync(cancellationToken);

        return JudgeImportRowDto.FromEntity(row);
    }
}
