using BirraPoint.Common.Messaging;
using BirraPoint.Common.Realtime;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using MediatR;

namespace BirraPoint.Judging.Tables.DomainEvents;

/// <summary>Tells the table's judges and the organizers a judge left the table (FR-039); queued for after the commit. Only
/// the organizers get the judge's name (contracts/signalr-hub.md).</summary>
internal sealed class JudgeRemovedHandler(IEventPublisher eventPublisher, IJudgeDirectory judgeDirectory, IAfterCommit afterCommit)
    : INotificationHandler<JudgeRemoved>
{
    public async Task Handle(JudgeRemoved notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        var tableId = notification.TableId;
        var judgeId = notification.JudgeId;
        var judgeDisplayName = (await judgeDirectory.GetDisplayNamesAsync([judgeId], cancellationToken).ConfigureAwait(false))[judgeId];

        afterCommit.Enqueue(async () =>
        {
            await eventPublisher.PublishToTableAsync(tableId, CompetitionEvents.JudgeRemoved, new { tableId, judgeId }, CancellationToken.None);
            await eventPublisher.PublishToOrganizersAsync(
                notification.CompetitionId, CompetitionEvents.JudgeRemoved, new { tableId, judgeId, judgeDisplayName }, CancellationToken.None);
        });
    }
}
