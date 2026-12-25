using BirraPoint.Common.Messaging;
using BirraPoint.Contracts.Organization.IntegrationEvents;
using MassTransit;

namespace BirraPoint.Judging.Integration;

/// <summary>Judging's reaction to a change in which beers a judge owns: a corrected email (FR-082), or a linked account or
/// participant (FR-248). The push to the organizers is queued on <see cref="IAfterCommit"/>: it goes out only once the
/// delivery committed and is dropped when it did not (FR-084).</summary>
internal sealed class AlertOrganizersOnJudgeConflict(JudgeConflictAlerts alerts, IAfterCommit afterCommit)
    : IConsumer<JudgeEmailChanged>, IConsumer<JudgeOwnershipChanged>
{
    public Task Consume(ConsumeContext<JudgeEmailChanged> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return AlertAsync(context.Message.CompetitionId, context.Message.JudgeId, context.CancellationToken);
    }

    public Task Consume(ConsumeContext<JudgeOwnershipChanged> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return AlertAsync(context.Message.CompetitionId, context.Message.JudgeId, context.CancellationToken);
    }

    private async Task AlertAsync(Guid competitionId, Guid judgeId, CancellationToken cancellationToken)
    {
        var found = await alerts.FindAsync(competitionId, judgeId, cancellationToken);
        if (found.Count > 0)
        {
            afterCommit.Enqueue(() => alerts.PushAsync(found));
        }
    }
}
