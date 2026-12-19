using BirraPoint.Common.Messaging;
using BirraPoint.Contracts.Judging.IntegrationEvents;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Persistence;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Evaluations.DomainEvents;

/// <summary>Once results were generated for a finalized competition a correction would leave them stale: the integration
/// event, staged with the correction, makes Publication refresh them (FR-083).</summary>
internal sealed class EvaluationCorrectedHandler(JudgingDbContext dbContext, ICompetitionAccess competitionAccess, IOutboxPublisher integrationEvents)
    : INotificationHandler<Domain.EvaluationCorrectedEvent>
{
    public async Task Handle(Domain.EvaluationCorrectedEvent notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        var tableId = notification.TableId;
        var competitionId = await dbContext.TastingTables.AsNoTracking()
            .Where(t => t.Id == tableId).Select(t => t.CompetitionId).SingleAsync(cancellationToken).ConfigureAwait(false);
        var competition = await competitionAccess.GetAsync(competitionId, cancellationToken).ConfigureAwait(false);

        if (competition?.State == CompetitionState.Finalized)
        {
            await integrationEvents.PublishAsync(
                new EvaluationCorrected(competitionId, notification.BeerEntryId, notification.EvaluationId), cancellationToken).ConfigureAwait(false);
        }
    }
}
