using BirraPoint.Common.Security;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Keycloak.Admin;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Judges.Jobs;

/// <summary>
/// R-20: creates (or reuses) the judge's Keycloak account eagerly, without sending an email; <see cref="SendInvitationConsumer"/>
/// performs the notification later, only on the organizer's explicit "Notify judges" action. Never persists the returned
/// temporary password (R-10's "no secrets" invariant): the later send generates and emails its own fresh one through the same
/// idempotent <c>EnsureUserWithTemporaryPasswordAsync</c> call. No status is kept; a thrown exception goes to the bus retry.
/// </summary>
/// <remarks>
/// Skips provisioning unless the judge's invitation is <see cref="InvitationStatus.Pending"/> with no send queued: a queued send
/// provisions the account itself, and the two messages are consumed in parallel on separate endpoints, so a late provisioning
/// would reset the temporary password the invitation email just delivered. Once the invitation has left Pending the password
/// was already issued (re-import consolidation and stale redeliveries publish this message for already-known judges).
/// Residual window: provisioning reads the invitation before Notify commits and calls Keycloak after the send's reset; the
/// recovery is an organizer resend.
/// </remarks>
internal sealed class ProvisionJudgeAccountConsumer(OrganizationDbContext dbContext, IKeycloakAdminClient keycloakAdminClient)
    : IConsumer<ProvisionJudgeAccount>
{
    public async Task Consume(ConsumeContext<ProvisionJudgeAccount> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var cancellationToken = context.CancellationToken;
        var judgeId = context.Message.JudgeId;

        var email = await dbContext.Judges
            .AsNoTracking()
            .Where(j => j.Id == judgeId)
            .Select(j => j.Email)
            .FirstOrDefaultAsync(cancellationToken);
        if (email is null)
        {
            return;
        }

        var invitationPending = await dbContext.Invitations.AnyAsync(
            i => i.JudgeId == judgeId && i.Status == InvitationStatus.Pending && i.SendQueuedAt == null, cancellationToken);
        if (!invitationPending)
        {
            return;
        }

        await keycloakAdminClient.EnsureUserWithTemporaryPasswordAsync(email, BirraPointKeycloak.JudgeRole, cancellationToken);
    }
}
