using BirraPoint.Contracts.Organization.IntegrationEvents;
using BuildingBlocks.Messaging;

namespace BirraPoint.Judging.Integration;

/// <summary>Drains rows that the previous outbox still holds, through the same reaction as the consumer (FR-128).</summary>
internal sealed class LegacyAlertOrganizersOnJudgeConflict(JudgeConflictAlerts alerts) : IIntegrationEventHandler<JudgeEmailChanged>
{
    public async Task HandleAsync(JudgeEmailChanged integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        var found = await alerts.FindAsync(integrationEvent.CompetitionId, integrationEvent.JudgeId, cancellationToken);
        if (found.Count > 0)
        {
            context.OnCommitted(_ => alerts.PushAsync(found));
        }
    }
}
