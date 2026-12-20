using BirraPoint.Contracts.Organization;
using BirraPoint.Publication.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Publication.Dispatch.GetStatus;

internal sealed class Handler(
    PublicationDbContext dbContext, ICurrentUser currentUser, ICompetitionAccess competitionAccess, IResultRecipients resultRecipients)
    : IRequestHandler<Request, IReadOnlyList<Response>?>
{
    public async Task<IReadOnlyList<Response>?> Handle(Request request, CancellationToken cancellationToken)
    {
        if (await competitionAccess.GetOwnedAsync(request.CompetitionId, currentUser.Sub, cancellationToken) is null)
        {
            return null;
        }

        var deliveries = await dbContext.ResultEmailDeliveries
            .AsNoTracking()
            .Where(d => d.CompetitionId == request.CompetitionId)
            .OrderBy(d => d.CreatedAt)
            .Select(d => new { d.ParticipantId, d.Status, d.Attempts, d.LastError })
            .ToListAsync(cancellationToken);

        var participantEmails = (await resultRecipients.GetRecipientsAsync(request.CompetitionId, cancellationToken))
            .ToDictionary(r => r.ParticipantId, r => r.Email);

        return deliveries
            .Select(d => new Response(
                d.ParticipantId,
                participantEmails.GetValueOrDefault(d.ParticipantId, string.Empty),
                d.Status.ToString(),
                d.Attempts,
                d.LastError))
            .ToList();
    }
}
