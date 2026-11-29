using System.Text.Json;
using BirraPoint.Common.Domain;
using BirraPoint.Common.Persistence;
using BirraPoint.Common.Persistence.Jobs;
using BirraPoint.Contracts.Organization;
using BirraPoint.Publication.Dispatch.Jobs;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Publication.Dispatch.GetStatus;

internal sealed class Handler(
    JobsDbContext dbContext, ICurrentUser currentUser, ICompetitionAccess competitionAccess, IResultRecipients resultRecipients)
    : IRequestHandler<Request, IReadOnlyList<Response>?>
{
    public async Task<IReadOnlyList<Response>?> Handle(Request request, CancellationToken cancellationToken)
    {
        if (await competitionAccess.GetOwnedAsync(request.CompetitionId, currentUser.Sub, cancellationToken) is null)
        {
            return null;
        }

        var jobs = await dbContext.DispatchJobs
            .AsNoTracking()
            .OfDispatchType(DispatchJobType.SendResultEmail)
            .Where(j => j.GroupKey == request.CompetitionId)
            .Select(j => new { j.PayloadJson, j.Status, j.Attempts, j.LastError })
            .ToListAsync(cancellationToken);

        var participantEmails = (await resultRecipients.GetRecipientsAsync(request.CompetitionId, cancellationToken))
            .ToDictionary(r => r.ParticipantId, r => r.Email);

        return jobs
            .Select(job =>
            {
                var participantId = JsonSerializer.Deserialize<SendResultEmailPayload>(job.PayloadJson)!.ParticipantId;
                return new Response(
                    participantId,
                    participantEmails.GetValueOrDefault(participantId, string.Empty),
                    job.Status.ToString(),
                    job.Attempts,
                    job.LastError);
            })
            .ToList();
    }
}
