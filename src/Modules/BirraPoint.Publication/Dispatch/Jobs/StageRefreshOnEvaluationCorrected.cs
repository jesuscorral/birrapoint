using BirraPoint.Common.Messaging;
using BirraPoint.Contracts.Judging.IntegrationEvents;
using BuildingBlocks.Jobs;
using MassTransit;

namespace BirraPoint.Publication.Dispatch.Jobs;

/// <summary>FR-083: a correction on a finalized competition stages one refresh job in the consumer's own transaction and
/// wakes the worker once it commits.</summary>
internal sealed class StageRefreshOnEvaluationCorrected(
    ResultsPipelineStaging staging, IJobWakeUp dispatchWakeUp, IAfterCommit afterCommit) : IConsumer<EvaluationCorrected>
{
    public async Task Consume(ConsumeContext<EvaluationCorrected> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (await staging.StageRefreshAsync(context.Message.CompetitionId, context.Message.BeerEntryId, context.CancellationToken))
        {
            afterCommit.Enqueue(() =>
            {
                dispatchWakeUp.Signal();
                return Task.CompletedTask;
            });
        }
    }
}
