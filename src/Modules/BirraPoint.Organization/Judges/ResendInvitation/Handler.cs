using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Judges.ResendInvitation;

internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser)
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

        // A judge who applied has an account already and was never invited: there is no invitation to send again.
        var invitation = await dbContext.Invitations.FirstOrDefaultAsync(i => i.JudgeId == judge.Id, cancellationToken);
        if (invitation is null)
        {
            return null;
        }

        // Back to Pending and queued again; the attempt total keeps running across send/resend cycles. The domain event
        // stages the send message in this transaction (FR-140).
        invitation.Resend(competition.Id);

        await dbContext.SaveChangesAsync(cancellationToken);

        return new Response(invitation.Status);
    }
}
