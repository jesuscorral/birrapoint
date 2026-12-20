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
/// Skips provisioning once the judge's invitation has left <see cref="InvitationStatus.Pending"/>: a password has already been
/// issued (or attempted) by the send, so calling the Keycloak admin call again would reset it out from under the judge with no
/// recovery path (re-import consolidation and stale redeliveries both publish this message for already-known judges).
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
            i => i.JudgeId == judgeId && i.Status == InvitationStatus.Pending, cancellationToken);
        if (!invitationPending)
        {
            return;
        }

        await keycloakAdminClient.EnsureUserWithTemporaryPasswordAsync(email, BirraPointKeycloak.JudgeRole, cancellationToken);
    }
}
