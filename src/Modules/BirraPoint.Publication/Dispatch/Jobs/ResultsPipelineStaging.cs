using BirraPoint.Common.Domain;
using BirraPoint.Contracts.Organization;
using BuildingBlocks.Jobs;

namespace BirraPoint.Publication.Dispatch.Jobs;

/// <summary>
/// What Publication does when Organization finalizes a competition (FR-036) or Judging corrects an evaluation of a
/// finalized one (FR-083): stages the dispatch job on the shared unit of work. The caller commits it with its own
/// delivery record, so a redelivery stages nothing more (FR-079), and wakes the worker after that commit. A competition
/// that no longer exists, or one that is not finalized when a refresh arrives, has nothing to publish and stages nothing.
/// </summary>
internal sealed class ResultsPipelineStaging(ICompetitionAccess competitionAccess, IJobQueue dispatchJobQueue)
{
    /// <summary>True when a job was staged.</summary>
    public async Task<bool> StageGeneratePdfsAsync(Guid competitionId, CancellationToken cancellationToken)
    {
        if (await competitionAccess.GetAsync(competitionId, cancellationToken) is null)
        {
            return false;
        }

        dispatchJobQueue.Stage(competitionId, DispatchJobType.GeneratePdfs, new { });
        return true;
    }

    /// <summary>True when a job was staged.</summary>
    public async Task<bool> StageRefreshAsync(Guid competitionId, Guid beerEntryId, CancellationToken cancellationToken)
    {
        var competition = await competitionAccess.GetAsync(competitionId, cancellationToken);
        if (competition is not { State: CompetitionState.Finalized })
        {
            return false;
        }

        dispatchJobQueue.Stage(competitionId, DispatchJobType.RefreshResults, new RefreshResultsPayload(beerEntryId));
        return true;
    }
}
