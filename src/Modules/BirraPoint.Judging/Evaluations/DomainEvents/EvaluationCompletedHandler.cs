using BirraPoint.Common.Messaging;
using BirraPoint.Common.Realtime;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Persistence;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Evaluations.DomainEvents;

/// <summary>Tells the organizers an evaluation was submitted, with the table's progress (FR-042), and the table's judges that
/// its progress changed (FR-180). The progress is counted
/// while the save is still open, in its transaction, including the evaluation being inserted; the push queued for after the
/// commit only sends, and never touches the context.</summary>
internal sealed class EvaluationCompletedHandler(
    JudgingDbContext dbContext, IEventPublisher eventPublisher, IEntryDirectory entryDirectory, IJudgeDirectory judgeDirectory, IAfterCommit afterCommit)
    : INotificationHandler<EvaluationCompleted>
{
    public async Task Handle(EvaluationCompleted notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        var tableId = notification.TableId;
        var competitionId = await dbContext.TastingTables.AsNoTracking()
            .Where(t => t.Id == tableId).Select(t => t.CompetitionId).SingleAsync(cancellationToken).ConfigureAwait(false);
        var blindCode = (await entryDirectory.GetSamplesAsync([notification.BeerEntryId], cancellationToken).ConfigureAwait(false))[notification.BeerEntryId].BlindCode;
        var judgeDisplayName = (await judgeDirectory.GetDisplayNamesAsync([notification.JudgeId], cancellationToken).ConfigureAwait(false))[notification.JudgeId];

        var tableProgress = await ComputeTableProgressAsync(tableId, cancellationToken).ConfigureAwait(false);

        afterCommit.Enqueue(async () =>
        {
            // The judges only learn that something changed, never who submitted or which sample (FR-177, FR-180).
            await eventPublisher.PublishToTableAsync(tableId, CompetitionEvents.TableProgressChanged, new { tableId }, CancellationToken.None);
            await eventPublisher.PublishToOrganizersAsync(
                competitionId, "EvaluationCompleted", new { tableId, blindCode, judgeDisplayName, tableProgress }, CancellationToken.None);
        });
    }

    private async Task<object> ComputeTableProgressAsync(Guid tableId, CancellationToken cancellationToken)
    {
        var judgeCount = await dbContext.TableJudges.CountAsync(tj => tj.TastingTableId == tableId && tj.RemovedAt == null, cancellationToken).ConfigureAwait(false);
        var sampleCount = await dbContext.TableSamples.CountAsync(ts => ts.TastingTableId == tableId, cancellationToken).ConfigureAwait(false);
        var expected = judgeCount * sampleCount;
        var stored = await dbContext.Evaluations.CountAsync(e => e.TastingTableId == tableId, cancellationToken).ConfigureAwait(false);
        var inserting = dbContext.ChangeTracker.Entries<Evaluation>().Count(e => e.State == EntityState.Added && e.Entity.TastingTableId == tableId);
        var completed = stored + inserting;
        var percent = expected == 0 ? 0 : (int)Math.Round(completed * 100.0 / expected, MidpointRounding.AwayFromZero);

        return new { completed, expected, percent };
    }
}
