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

        var participantIds = request.ParticipantIds.ToList();
        var failed = await dbContext.ResultEmailDeliveries
            .Where(d => d.CompetitionId == request.CompetitionId
                && d.Status == DispatchStatus.Failed
                && participantIds.Contains(d.ParticipantId))
            .ToListAsync(cancellationToken);

        foreach (var delivery in failed)
        {
            delivery.Retry();
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }
}
