using BirraPoint.Common.Messaging;
using BirraPoint.Common.Realtime;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using MediatR;

namespace BirraPoint.Judging.TastingOrder.DomainEvents;

/// <summary>Tells the table's judges and the organizers the order was fixed (US6); same payload to both groups
/// (contracts/signalr-hub.md). Queued for after the commit.</summary>
internal sealed class TableOrderFixedHandler(IEventPublisher eventPublisher, IJudgeDirectory judgeDirectory, IEntryDirectory entryDirectory, IAfterCommit afterCommit)
    : INotificationHandler<TableOrderFixed>
{
    public async Task Handle(TableOrderFixed notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        var samples = await entryDirectory.GetSamplesAsync(notification.OrderedBeerEntryIds, cancellationToken).ConfigureAwait(false);
        var fixedByDisplayName = (await judgeDirectory.GetDisplayNamesAsync([notification.FixedByJudgeId], cancellationToken).ConfigureAwait(false))[notification.FixedByJudgeId];
        var orderedSamples = notification.OrderedBeerEntryIds
            .Select((beerEntryId, index) => new { beerEntryId, blindCode = samples[beerEntryId].BlindCode, sequenceOrder = index + 1 })
            .ToList();
        var payload = new { tableId = notification.TableId, orderedSamples, fixedByDisplayName };

        afterCommit.Enqueue(async () =>
        {
            await eventPublisher.PublishToTableAsync(notification.TableId, "TableOrderFixed", payload, CancellationToken.None);
            await eventPublisher.PublishToOrganizersAsync(notification.CompetitionId, "TableOrderFixed", payload, CancellationToken.None);
        });
    }
}
