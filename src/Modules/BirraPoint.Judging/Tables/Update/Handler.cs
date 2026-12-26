using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Errors;
using BirraPoint.Judging.Persistence;
using BirraPoint.Judging.Tables.Shared;
using BirraPoint.Judging.Tables.Shared.Dtos;
using BuildingBlocks.Audit;
using BuildingBlocks.Identity;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Tables.Update;

internal sealed class Handler(
    JudgingDbContext dbContext, ICurrentUser currentUser, ICompetitionAccess competitionAccess, IAuditWriter auditWriter,
    IConflictOfInterestChecker conflictChecker, IJudgeDirectory judgeDirectory, IEntryDirectory entryDirectory,
    TableProjector tableProjector)
    : IRequestHandler<Request, TableMutationResult?>
{
    public async Task<TableMutationResult?> Handle(Request request, CancellationToken cancellationToken)
    {
        var competition = await competitionAccess.GetOwnedAsync(request.CompetitionId, currentUser.Sub, cancellationToken);

        if (competition is null)
        {
            return null;
        }

        // InEvaluation (live judge removal) reads untracked: LiveJudgeRemoval re-reads the rows it
        // mutates under a row lock and must be their first tracked instance (no stale identity map).
        var isInEvaluationState = competition.State == CompetitionState.InEvaluation;
        var tableQuery = dbContext.TastingTables
            .Include(t => t.Judges)
            .Include(t => t.Samples)
            .Where(t => t.Id == request.TableId && t.CompetitionId == competition.Id);
        var table = await (isInEvaluationState ? tableQuery.AsNoTracking() : tableQuery).FirstOrDefaultAsync(cancellationToken);

        if (table is null)
        {
            return null;
        }

        // Checked before anything else, per the contract's PUT semantics: a closed table is
        // terminal regardless of competition state.
        if (table.State == TableState.Closed)
        {
            throw new JudgingException(JudgingError.TableClosed, "This table is closed and can no longer be edited.");
        }

        // InEvaluation: the only accepted edit is a pure judge removal (FR-039) — see LiveJudgeRemoval.
        if (isInEvaluationState)
        {
            return await LiveJudgeRemoval.ApplyAsync(
                dbContext, tableProjector, auditWriter, table.Id,
                request.Name, request.JudgeIds, request.BeerEntryIds, cancellationToken);
        }

        // Otherwise the same state gate as CreateTable (data-model.md §Competition state gates).
        if (competition.State is not (CompetitionState.Draft or CompetitionState.Active))
        {
            throw new JudgingException(
                JudgingError.InvalidStateTransition,
                "Tables can only be edited while the competition is in Draft or Active state.");
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await JudgeSeating.EnsureStillJudgesAsync(judgeDirectory, competition.Id, request.JudgeIds, cancellationToken);
        await EntrySeating.EnsureStillEntriesAsync(entryDirectory, competition.Id, request.BeerEntryIds, cancellationToken);

        table.Rename(request.Name);

        var bosFlaggedEntryIds = await TableAssignmentApplier.ApplyAsync(
            dbContext, conflictChecker, table, request.JudgeIds, request.BeerEntryIds, cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var dto = await tableProjector.ProjectAsync(table.Id, cancellationToken);

        return TableMutationResult.From(dto, bosFlaggedEntryIds);
    }
}
