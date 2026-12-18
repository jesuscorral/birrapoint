using BirraPoint.Contracts.Judging.IntegrationEvents;
using BirraPoint.Contracts.Organization.IntegrationEvents;
using BuildingBlocks.Jobs;
using BuildingBlocks.Messaging;

namespace BirraPoint.Publication.Dispatch.Jobs;

/// <summary>Drains rows that the previous outbox still holds, through the same reaction as the consumers (FR-128).</summary>
internal sealed class LegacyStageGeneratePdfsOnCompetitionFinalized(ResultsPipelineStaging staging, IJobWakeUp dispatchWakeUp)
    : IIntegrationEventHandler<CompetitionFinalized>
{
    public async Task HandleAsync(CompetitionFinalized integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        if (await staging.StageGeneratePdfsAsync(integrationEvent.CompetitionId, cancellationToken))
        {
            context.OnCommitted(_ =>
            {
                dispatchWakeUp.Signal();
                return Task.CompletedTask;
            });
        }
    }
}

/// <summary>Drains rows that the previous outbox still holds, through the same reaction as the consumers (FR-128).</summary>
internal sealed class LegacyStageRefreshOnEvaluationCorrected(ResultsPipelineStaging staging, IJobWakeUp dispatchWakeUp)
    : IIntegrationEventHandler<EvaluationCorrected>
{
    public async Task HandleAsync(EvaluationCorrected integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        if (await staging.StageRefreshAsync(integrationEvent.CompetitionId, integrationEvent.BeerEntryId, cancellationToken))
        {
            context.OnCommitted(_ =>
            {
                dispatchWakeUp.Signal();
                return Task.CompletedTask;
            });
        }
    }
}
