using BirraPoint.Common.Messaging;
using BirraPoint.Common.Persistence;
using BirraPoint.Contracts.Judging;
using BirraPoint.Contracts.Organization;
using BirraPoint.Publication.Dispatch.Jobs;
using BirraPoint.Publication.Dispatch.Shared;
using BirraPoint.Publication.Domain;
using BirraPoint.Publication.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Publication.Integration;

/// <summary>Publication's implementation of <see cref="IStoredResults"/>.</summary>
internal sealed class StoredResults(
    PublicationDbContext dbContext, SharedTransaction sharedTransaction, IStoredEvaluations storedEvaluations, IOutboxPublisher background)
    : IStoredResults
{
    public async Task<IReadOnlySet<Guid>> GetInProgressAsync(
        IReadOnlyCollection<Guid> competitionIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(competitionIds);
        if (competitionIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var pipelines = await dbContext.ResultsPipelines
            .AsNoTracking()
            .Where(p => competitionIds.Contains(p.CompetitionId))
            .ToDictionaryAsync(p => p.CompetitionId, cancellationToken);
        var archived = await dbContext.ResultsArchives
            .AsNoTracking()
            .Where(a => competitionIds.Contains(a.CompetitionId))
            .Select(a => a.CompetitionId)
            .ToListAsync(cancellationToken);
        var sending = await dbContext.ResultEmailDeliveries
            .AsNoTracking()
            .Where(d => competitionIds.Contains(d.CompetitionId)
                && (d.Status == DispatchStatus.Pending || d.Status == DispatchStatus.Running))
            .Select(d => d.CompetitionId)
            .Distinct()
            .ToListAsync(cancellationToken);

        // Without a row the pipeline has not started, unless a stored archive proves that it ended (FR-139).
        return competitionIds
            .Where(id => sending.Contains(id)
                || (!archived.Contains(id) && (!pipelines.TryGetValue(id, out var pipeline) || IsProducing(pipeline))))
            .ToHashSet();
    }

    private static bool IsProducing(ResultsPipeline pipeline) =>
        pipeline.SheetsStatus is DispatchStatus.Pending or DispatchStatus.Running
        || (pipeline.SheetsStatus == DispatchStatus.Completed && pipeline.ArchiveStatus is DispatchStatus.Pending or DispatchStatus.Running);

    public async Task ForgetAsync(
        Guid competitionId, Guid? judgeId, Guid? participantId, CancellationToken cancellationToken = default)
    {
        sharedTransaction.Enlist(dbContext);

        // A refresh that already read the name finishes first, and the next one reads what this transaction leaves.
        await dbContext.LockPipelineAsync(competitionId, cancellationToken);
        if (participantId is { } participant)
        {
            await dbContext.ResultEmailDeliveries
                .Where(d => d.CompetitionId == competitionId && d.ParticipantId == participant)
                .ExecuteDeleteAsync(cancellationToken);
        }

        if (judgeId is not { } judge)
        {
            return;
        }

        var evaluated = await storedEvaluations.GetEvaluatedEntryIdsAsync(judge, cancellationToken);
        var sheets = await dbContext.GeneratedScoreSheets
            .Where(s => evaluated.Contains(s.BeerEntryId))
            .ExecuteDeleteAsync(cancellationToken);
        if (sheets > 0)
        {
            await dbContext.ResultsArchives.Where(a => a.CompetitionId == competitionId).ExecuteDeleteAsync(cancellationToken);
            await background.PublishAsync(new RebuildResults(competitionId), cancellationToken);
        }
    }
}
