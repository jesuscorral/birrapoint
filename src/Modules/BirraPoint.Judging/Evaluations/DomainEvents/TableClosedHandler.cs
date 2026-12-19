using BirraPoint.Common.Messaging;
using BirraPoint.Common.Realtime;
using BirraPoint.Judging.Domain;
using MediatR;

namespace BirraPoint.Judging.Evaluations.DomainEvents;

/// <summary>Tells the table's judges it closed and the organizers it closed with the consolidated means (FR-033, FR-042);
/// two payload shapes, one per audience (contracts/signalr-hub.md). The means come from the event, computed once when closing; queued for after the commit.</summary>
internal sealed class TableClosedHandler(IEventPublisher eventPublisher, IAfterCommit afterCommit)
    : INotificationHandler<TableClosed>
{
    public Task Handle(TableClosed notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        var tableId = notification.TableId;
        var consolidatedScores = notification.ConsolidatedScores;

        afterCommit.Enqueue(async () =>
        {
            await eventPublisher.PublishToTableAsync(tableId, "TableClosed", new { tableId }, CancellationToken.None);
            await eventPublisher.PublishToOrganizersAsync(
                notification.CompetitionId, "TableClosed", new { tableId, consolidatedScores }, CancellationToken.None);
        });
        return Task.CompletedTask;
    }
}
