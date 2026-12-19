using BirraPoint.Common.Messaging;
using BirraPoint.Contracts.Judging.IntegrationEvents;
using MediatR;

namespace BirraPoint.Judging.Tables.DomainEvents;

/// <summary>Stages the integration event with the table edit so Organization recomputes the competition-wide Best of Show
/// flags after delivery (FR-018).</summary>
internal sealed class TableJudgesChangedHandler(IOutboxPublisher integrationEvents) : INotificationHandler<Domain.TableJudgesChangedEvent>
{
    public Task Handle(Domain.TableJudgesChangedEvent notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return integrationEvents.PublishAsync(
            new TableJudgesChanged(notification.CompetitionId, notification.TableId, notification.AddedJudgeIds, notification.RemovedJudgeIds),
            cancellationToken);
    }
}
