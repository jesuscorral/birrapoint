using BirraPoint.Contracts.Organization;
using BirraPoint.Publication.Domain;
using BirraPoint.Publication.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Publication.Dispatch.Retry;

/// <summary>Re-queues failed result emails (FR-041, FR-137): each selected delivery that is <c>Failed</c> starts a new round and
/// raises <see cref="ResultEmailRetryRequested"/>, whose handler stages a fresh send message in the outbox with this commit.
/// Only <c>Failed</c> deliveries: a <c>Completed</c> one would send the email twice, a <c>Pending</c> or <c>Running</c> one is
/// still being delivered.</summary>
internal sealed class Handler(PublicationDbContext dbContext, ICurrentUser currentUser, ICompetitionAccess competitionAccess)
    : IRequestHandler<Request, bool>
{
    public async Task<bool> Handle(Request request, CancellationToken cancellationToken)
    {
        if (await competitionAccess.GetOwnedAsync(request.CompetitionId, currentUser.Sub, cancellationToken) is null)
        {
            return false;
        }

        var participantIds = request.ParticipantIds.ToArray();

        // Concurrent retries of the same delivery would each see it Failed and stage a send message. The row lock makes
        // the later ones wait; PostgreSQL then re-checks the Failed filter on the updated row and they get no rows.
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var failed = await dbContext.ResultEmailDeliveries
            .FromSqlInterpolated($@"SELECT * FROM publication.""ResultEmailDeliveries""
                WHERE ""CompetitionId"" = {request.CompetitionId} AND ""Status"" = {nameof(DispatchStatus.Failed)}
                AND ""ParticipantId"" = ANY({participantIds}) FOR UPDATE")
            .ToListAsync(cancellationToken);

        foreach (var delivery in failed)
        {
            delivery.Retry();
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
