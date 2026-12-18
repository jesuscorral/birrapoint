using BirraPoint.Contracts.Judging.IntegrationEvents;
using BuildingBlocks.Messaging;

namespace BirraPoint.Organization.Integration;

/// <summary>Drains rows that the previous outbox still holds, through the same reaction as the consumer (FR-128).</summary>
internal sealed class LegacyUpdateBosFlagsOnTableJudgesChanged(BosFlagsOnTableJudgesChanged reaction)
    : IIntegrationEventHandler<TableJudgesChanged>
{
    public Task HandleAsync(TableJudgesChanged integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        reaction.ApplyAsync(integrationEvent, cancellationToken);
}
