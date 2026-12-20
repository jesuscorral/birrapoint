using MassTransit;

namespace BirraPoint.Publication.Dispatch.Jobs;

// Queues are named after the consumer type. These two consumers were renamed after they shipped, so the definitions pin the
// original queue names: messages left in the old queues at deployment must still be consumed (FR-142). The endpoint
// configuration callbacks of the bus (retry, outbox) apply to definition endpoints as to any other.

internal sealed class StartPipelineOnCompetitionFinalizedDefinition : ConsumerDefinition<StartPipelineOnCompetitionFinalized>
{
    public StartPipelineOnCompetitionFinalizedDefinition() => EndpointName = "StageGeneratePdfsOnCompetitionFinalized";
}

internal sealed class RequestRefreshOnEvaluationCorrectedDefinition : ConsumerDefinition<RequestRefreshOnEvaluationCorrected>
{
    public RequestRefreshOnEvaluationCorrectedDefinition() => EndpointName = "StageRefreshOnEvaluationCorrected";
}
