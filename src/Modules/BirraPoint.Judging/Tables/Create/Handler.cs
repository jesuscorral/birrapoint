using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Errors;
using BirraPoint.Judging.Persistence;
using BirraPoint.Judging.Tables.Shared;
using BirraPoint.Judging.Tables.Shared.Dtos;
using BuildingBlocks.Identity;
using MediatR;

namespace BirraPoint.Judging.Tables.Create;

internal sealed class Handler(
    JudgingDbContext dbContext, ICurrentUser currentUser, ICompetitionAccess competitionAccess, IConflictOfInterestChecker conflictChecker,
    IJudgeDirectory judgeDirectory, IEntryDirectory entryDirectory,
    TableProjector tableProjector)
    : IRequestHandler<Request, TableMutationResult?>
{
    /// <summary>Returns null when the competition is not found or not owned by the caller — the
    /// endpoint maps that to a plain 404.</summary>
    public async Task<TableMutationResult?> Handle(Request request, CancellationToken cancellationToken)
    {
        var competition = await FindOwnedCompetitionAsync(request.CompetitionId, cancellationToken);
        if (competition is null)
        {
            return null;
        }

        EnsureTablesCanBeCreated(competition);

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await JudgeSeating.EnsureStillJudgesAsync(judgeDirectory, competition.Id, request.JudgeIds, cancellationToken);
        await EntrySeating.EnsureStillEntriesAsync(entryDirectory, competition.Id, request.BeerEntryIds, cancellationToken);

        var table = AddTable(competition, request.Name);

        var bosFlaggedEntryIds = await TableAssignmentApplier.ApplyAsync(
            dbContext, conflictChecker, table, request.JudgeIds, request.BeerEntryIds, cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await BuildResultAsync(table.Id, bosFlaggedEntryIds, cancellationToken);
    }

    private Task<CompetitionSnapshot?> FindOwnedCompetitionAsync(Guid competitionId, CancellationToken cancellationToken) =>
        competitionAccess.GetOwnedAsync(competitionId, currentUser.Sub, cancellationToken);

    /// <summary>Table setup is organizer work only while it can still affect judging (data-model.md
    /// §Competition state gates — Draft/Active "setup still editable"), same gate UploadBeerImport
    /// already applies to entry import.</summary>
    private static void EnsureTablesCanBeCreated(CompetitionSnapshot competition)
    {
        if (competition.State is not (CompetitionState.Draft or CompetitionState.Active))
        {
            throw new JudgingException(
                JudgingError.InvalidStateTransition,
                "Tables can only be created while the competition is in Draft or Active state.");
        }
    }

    private TastingTable AddTable(CompetitionSnapshot competition, string name)
    {
        var table = new TastingTable(competition.Id, name);
        dbContext.TastingTables.Add(table);
        return table;
    }

    private async Task<TableMutationResult> BuildResultAsync(
        Guid tableId, IReadOnlyList<Guid> bosFlaggedEntryIds, CancellationToken cancellationToken)
    {
        var table = await tableProjector.ProjectAsync(tableId, cancellationToken);
        return TableMutationResult.From(table, bosFlaggedEntryIds);
    }
}
