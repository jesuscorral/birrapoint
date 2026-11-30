using BirraPoint.Common.Domain;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using BuildingBlocks.Jobs;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Judges.ResendInvitation;

internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, IJobQueue dispatchJobQueue)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        var competition = await dbContext.Competitions
            .FirstOrDefaultAsync(c => c.Id == request.CompetitionId && c.CreatedByUserId == currentUser.Sub, cancellationToken);

        if (competition is null)
        {
            return null;
        }

        var judge = await dbContext.Judges
            .FirstOrDefaultAsync(j => j.Id == request.JudgeId && j.CompetitionId == competition.Id, cancellationToken);

        if (judge is null)
        {
            return null;
        }

        var invitation = await dbContext.Invitations.FirstAsync(i => i.JudgeId == judge.Id, cancellationToken);

        // Attempts is a running total across every send/resend cycle (mirrors DispatchJob.Attempts'
        // own convention) — only the delivery status resets here.
        invitation.Status = InvitationStatus.Pending;

        await dbContext.SaveChangesAsync(cancellationToken);

        await dispatchJobQueue.EnqueueAsync(
            competition.Id, DispatchJobType.SendInvitation, new { JudgeId = judge.Id }, cancellationToken);

        return new Response(invitation.Status);
    }
}
