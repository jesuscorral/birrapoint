using BirraPoint.Common.Messaging;
using BirraPoint.Contracts.Organization.IntegrationEvents;
using MassTransit;

namespace BirraPoint.Judging.Integration;

/// <summary>Judging's reaction to a corrected judge email (FR-082). The push to the organizers is queued on
/// <see cref="IAfterCommit"/>: it goes out only once the delivery committed and is dropped when it did not (FR-084).</summary>
internal sealed class AlertOrganizersOnJudgeConflict(JudgeConflictAlerts alerts, IAfterCommit afterCommit) : IConsumer<JudgeEmailChanged>
{
    public async Task Consume(ConsumeContext<JudgeEmailChanged> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var found = await alerts.FindAsync(context.Message.CompetitionId, context.Message.JudgeId, context.CancellationToken);
        if (found.Count > 0)
        {
            afterCommit.Enqueue(() => alerts.PushAsync(found));
        }
    }
}
