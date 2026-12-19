using BirraPoint.Common.Messaging;
using BirraPoint.Common.Realtime;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Persistence;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Evaluations.DomainEvents;

/// <summary>The one place discrepancy notifications are built (FR-031): the events describe the entry as a whole, not a
/// judge, and go to both the table's judges and the competition's organizers (contracts/signalr-hub.md). Queued for after
/// the commit, so a rolled-back save never announces one.</summary>
internal sealed class DiscrepancyHandler(JudgingDbContext dbContext, IEventPublisher eventPublisher, IEntryDirectory entryDirectory, IAfterCommit afterCommit)
    : INotificationHandler<DiscrepancyRaised>, INotificationHandler<DiscrepancyResolved>
{
    public async Task Handle(DiscrepancyRaised notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        await QueueAsync(
            CompetitionEvents.DiscrepancyRaised, notification.TableId, notification.BeerEntryId,
            blindCode => new { alertId = (Guid?)notification.AlertId, tableId = notification.TableId, blindCode, involvedJudgeIds = notification.InvolvedJudgeIds },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task Handle(DiscrepancyResolved notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        await QueueAsync(
            CompetitionEvents.DiscrepancyResolved, notification.TableId, notification.BeerEntryId,
            blindCode => new { alertId = (Guid?)notification.AlertId, tableId = notification.TableId, blindCode },
            cancellationToken).ConfigureAwait(false);
    }

    private async Task QueueAsync(string eventName, Guid tableId, Guid beerEntryId, Func<string, object> payload, CancellationToken cancellationToken)
    {
        var competitionId = await dbContext.TastingTables.AsNoTracking()
            .Where(t => t.Id == tableId).Select(t => t.CompetitionId).SingleAsync(cancellationToken).ConfigureAwait(false);
        var blindCode = (await entryDirectory.GetSamplesAsync([beerEntryId], cancellationToken).ConfigureAwait(false))[beerEntryId].BlindCode;
        var body = payload(blindCode);

        afterCommit.Enqueue(async () =>
        {
            await eventPublisher.PublishToTableAsync(tableId, eventName, body, CancellationToken.None);
            await eventPublisher.PublishToOrganizersAsync(competitionId, eventName, body, CancellationToken.None);
        });
    }
}
