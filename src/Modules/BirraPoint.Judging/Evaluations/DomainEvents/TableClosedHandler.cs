using BirraPoint.Common.Messaging;
using BirraPoint.Common.Realtime;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Evaluations.CloseTable;
using BirraPoint.Judging.Persistence;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Evaluations.DomainEvents;

/// <summary>Tells the table's judges it closed and the organizers it closed with the consolidated means (FR-033, FR-042);
/// two payload shapes, one per audience (contracts/signalr-hub.md). Queued for after the commit.</summary>
internal sealed class TableClosedHandler(JudgingDbContext dbContext, IEventPublisher eventPublisher, IEntryDirectory entryDirectory, IAfterCommit afterCommit)
    : INotificationHandler<TableClosed>
{
    public async Task Handle(TableClosed notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        var tableId = notification.TableId;
        var totals = await dbContext.Evaluations
            .AsNoTracking()
            .Where(e => e.TastingTableId == tableId)
            .Select(e => new { e.BeerEntryId, e.Total })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var blindCodes = (await entryDirectory.GetSamplesAsync([.. totals.Select(t => t.BeerEntryId).Distinct()], cancellationToken).ConfigureAwait(false))
            .ToDictionary(kv => kv.Key, kv => kv.Value.BlindCode);
        var consolidatedScores = totals
            .GroupBy(e => e.BeerEntryId)
            .Select(g => new ConsolidatedScoreDto(blindCodes[g.Key], Evaluation.ConsolidatedMean(g.Select(e => e.Total).ToList())))
            .ToList();

        afterCommit.Enqueue(async () =>
        {
            await eventPublisher.PublishToTableAsync(tableId, "TableClosed", new { tableId }, CancellationToken.None);
            await eventPublisher.PublishToOrganizersAsync(
                notification.CompetitionId, "TableClosed", new { tableId, consolidatedScores }, CancellationToken.None);
        });
    }
}
