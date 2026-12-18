using BirraPoint.Common.Messaging;
using BirraPoint.Contracts.Organization.IntegrationEvents;
using BuildingBlocks.Jobs;
using MassTransit;

namespace BirraPoint.Publication.Dispatch.Jobs;

/// <summary>Starts the results pipeline when a competition is finalized (FR-036). The job is staged in the consumer's
/// own transaction; the worker is woken once that transaction commits.</summary>
internal sealed class StageGeneratePdfsOnCompetitionFinalized(
    ResultsPipelineStaging staging, IJobWakeUp dispatchWakeUp, IAfterCommit afterCommit) : IConsumer<CompetitionFinalized>
{
    public async Task Consume(ConsumeContext<CompetitionFinalized> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (await staging.StageGeneratePdfsAsync(context.Message.CompetitionId, context.CancellationToken))
        {
            afterCommit.Enqueue(() =>
            {
                dispatchWakeUp.Signal();
                return Task.CompletedTask;
            });
        }
    }
}
