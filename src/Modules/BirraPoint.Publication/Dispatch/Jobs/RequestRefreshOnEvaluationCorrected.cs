using BirraPoint.Common.Messaging;
using BirraPoint.Contracts.Judging.IntegrationEvents;
using BirraPoint.Contracts.Organization;
using MassTransit;

namespace BirraPoint.Publication.Dispatch.Jobs;

/// <summary>FR-083: a correction on a finalized competition publishes one <see cref="RefreshResults"/> in the consumer's own
/// transaction. A competition that is not finalized (or no longer exists) has no results to refresh.</summary>
internal sealed class RequestRefreshOnEvaluationCorrected(ICompetitionAccess competitionAccess, IOutboxPublisher background) : IConsumer<EvaluationCorrected>
{
    public async Task Consume(ConsumeContext<EvaluationCorrected> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var competition = await competitionAccess.GetAsync(context.Message.CompetitionId, context.CancellationToken);
        if (competition is not { State: CompetitionState.Finalized })
        {
            return;
        }

        await background.PublishAsync(new RefreshResults(context.Message.CompetitionId, context.Message.BeerEntryId), context.CancellationToken);
    }
}
