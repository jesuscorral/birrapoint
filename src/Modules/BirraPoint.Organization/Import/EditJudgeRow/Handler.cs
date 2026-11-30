using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.Import.Shared;
using BirraPoint.Organization.Import.Shared.Dtos;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Import.EditJudgeRow;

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

        if (row.Status == JudgeImportRowStatus.Excluded)
        {
            // Excluded is terminal for a row (judge-import-file.md §Row validation outcomes) —
            // editing it back to Valid/Invalid here would silently un-exclude it.
            throw new OrganizationException(
                OrganizationError.InvalidImportFile,
                "An excluded row cannot be edited; re-upload the file to restore it.");
        }

        var edit = request.Row;
        row.Name = edit.Name;
        row.Email = edit.Email;
        row.BjcpRank = edit.BjcpRank;
        row.BjcpId = edit.BjcpId;
        row.PreferredCategory = edit.PreferredCategory;
        row.Preferences = edit.Preferences;

        var isComplete =
            !string.IsNullOrWhiteSpace(row.Name)
            && !string.IsNullOrWhiteSpace(row.Email)
            && ImportEmail.IsWellFormed(row.Email);

        if (isComplete)
        {
            row.Status = JudgeImportRowStatus.Valid;
            row.ErrorMessage = null;
        }
        else
        {
            row.Status = JudgeImportRowStatus.Invalid;
            row.ErrorMessage = "Row still has unresolved required fields (a name and a valid email).";
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        return JudgeImportRowDto.FromEntity(row);
    }
}
