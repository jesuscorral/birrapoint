using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Judges.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Judges.Notify;

/// <summary>
/// FR-059/R-20: the explicit "Notify judges" action, decoupled from both provisioning paths
/// (RegisterJudges/FR-014, ConsolidateJudgeImport/FR-057) — enqueues SendInvitation for every
/// judge in the competition whose invitation is still Pending. A judge already Sent/Failed is
/// untouched (use the per-judge resend, the ResendInvitation slice, for those). Invitations whose send is already queued
/// are skipped, so repeated notifies never duplicate emails (FR-140).
/// </summary>
internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        var owned = await dbContext.Competitions
            .AnyAsync(c => c.Id == request.CompetitionId && c.CreatedByUserId == currentUser.Sub, cancellationToken);

        if (!owned)
        {
            return null;
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // The invitation only flips to Sent when the consumer delivers, so two back-to-back
        // notifies would otherwise both see Pending and queue duplicate sends (second temp password
        // + duplicate email). Row lock on the competition serializes concurrent notifies so the
        // queued-marker check below is race-free; the loser sees the winner's committed markers.
        _ = await dbContext.Competitions
            .FromSqlInterpolated($"SELECT * FROM organization.\"Competitions\" WHERE \"Id\" = {request.CompetitionId} FOR UPDATE")
            .SingleAsync(cancellationToken);

        var toQueue = await dbContext.Judges
            .Where(j => j.CompetitionId == request.CompetitionId)
            .Join(
                dbContext.Invitations.Where(i => i.Status == InvitationStatus.Pending && i.SendQueuedAt == null),
                judge => judge.Id,
                invitation => invitation.JudgeId,
                (judge, invitation) => new { Judge = judge, Invitation = invitation })
            .ToListAsync(cancellationToken);

        foreach (var pending in toQueue)
        {
            pending.Invitation.QueueSend(request.CompetitionId);
        }

        // The domain events stage one SendInvitation message per queued invitation in this transaction (FR-140).
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new Response(toQueue.Select(q => new NotifiedJudgeDto(q.Judge.Id, q.Judge.Email)).ToList());
    }
}
