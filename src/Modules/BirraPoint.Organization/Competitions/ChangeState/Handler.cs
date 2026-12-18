using BirraPoint.Common.Messaging;
using BirraPoint.Common.Realtime;
using BirraPoint.Contracts.Organization;
using BirraPoint.Contracts.Organization.IntegrationEvents;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Audit;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Competitions.ChangeState;

internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, IAuditWriter auditWriter, IEventPublisher eventPublisher,
    ICompetitionFinalizationGuard finalizationGuard, IOutboxPublisher integrationEvents)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(
        Request request, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // Row lock serializes concurrent transitions: racing requests must not all pass Competition.ChangeState on
        // the same stale state and each stage an audit row (or a GeneratePdfs job). Losers re-read the
        // committed state after the winner releases the lock and get a 409. The ownership filter stays in
        // the locked query so an unowned competition is still a plain 404.
        var sub = currentUser.Sub;
        var competition = await dbContext.Competitions
            .FromSqlInterpolated(
                $"SELECT * FROM organization.\"Competitions\" WHERE \"Id\" = {request.Id} AND \"CreatedByUserId\" = {sub} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);

        if (competition is null)
        {
            return null;
        }

        // The open tables belong to Judging: they are loaded here and the aggregate decides (FR-006, FR-032).
        IReadOnlyCollection<Guid> openTableIds = request.Target == CompetitionState.Finalized
            ? await finalizationGuard.GetOpenTableIdsAsync(competition.Id, cancellationToken)
            : [];

        var previousState = competition.State;
        competition.ChangeState(request.Target, openTableIds);

        // Audit stages via the change tracker (does not call SaveChanges) — must run before our
        // own SaveChangesAsync so both commit in the same transaction.
        auditWriter.Record(
            "CompetitionStateChanged",
            nameof(Competition),
            competition.Id.ToString(),
            before: new { State = previousState },
            after: new { State = competition.State });

        // The event is staged in the shared messaging outbox with the state change and audit in one SaveChanges
        // (FR-077); Publication reacts after delivery (FR-036), never inside this transaction.
        if (request.Target == CompetitionState.Finalized)
        {
            await integrationEvents.PublishAsync(new CompetitionFinalized(competition.Id), cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // Emitted only after the transaction above commits (contracts/signalr-hub.md §Delivery
        // semantics) — never before, to avoid phantom events from a rolled-back change.
        await eventPublisher.PublishToOrganizersAsync(
            competition.Id,
            "CompetitionStateChanged",
            new { competitionId = competition.Id, state = competition.State },
            CancellationToken.None);

        return new Response(competition.State);
    }
}
