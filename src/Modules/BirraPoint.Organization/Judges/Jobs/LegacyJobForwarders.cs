using System.Text.Json;
using BirraPoint.Common.Domain;
using BirraPoint.Common.Messaging;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Jobs;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Judges.Jobs;

/// <summary>Payload the legacy queue stored for a <c>ProvisionJudgeAccount</c> job.</summary>
internal sealed record ProvisionJudgeAccountPayload(Guid JudgeId);

/// <summary>Payload the legacy queue stored for a <c>SendInvitation</c> job.</summary>
internal sealed record SendInvitationPayload(Guid JudgeId);

/// <summary>
/// Drains a legacy <c>ProvisionJudgeAccount</c> job into the new consumer: publishes the message through the shared outbox
/// and commits it, so work pending at deployment still runs (FR-142, ADR-0047). Nothing enqueues these jobs any more.
/// </summary>
internal sealed class ProvisionJudgeAccountForwarder(IOutboxPublisher background, MessagingDbContext messaging) : IJobHandler
{
    public string Type => DispatchJobType.ProvisionJudgeAccount;

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        var payload = JsonSerializer.Deserialize<ProvisionJudgeAccountPayload>(job.PayloadJson)
            ?? throw new InvalidOperationException($"DispatchJob {job.Id} has an empty ProvisionJudgeAccount payload.");

        await background.PublishAsync(new ProvisionJudgeAccount(payload.JudgeId), cancellationToken);
        await messaging.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>
/// Drains a legacy <c>SendInvitation</c> job into the new consumer. The consumer sends only for a queued invitation, so the
/// forwarder queues it first when the migration backfill has not already marked it, and publishes the message directly when it
/// has. An invitation that was sent in the meantime sends nothing (FR-142).
/// </summary>
internal sealed class SendInvitationForwarder(OrganizationDbContext dbContext, IOutboxPublisher background, MessagingDbContext messaging) : IJobHandler
{
    public string Type => DispatchJobType.SendInvitation;

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        var payload = JsonSerializer.Deserialize<SendInvitationPayload>(job.PayloadJson)
            ?? throw new InvalidOperationException($"DispatchJob {job.Id} has an empty SendInvitation payload.");

        var invitation = await dbContext.Invitations.FirstOrDefaultAsync(i => i.JudgeId == payload.JudgeId, cancellationToken);
        if (invitation is null || invitation.Status == InvitationStatus.Sent)
        {
            return;
        }

        if (invitation.SendQueuedAt is null)
        {
            // Raises the domain event whose handler publishes the message with this save.
            invitation.Resend(job.GroupKey);
            await dbContext.SaveChangesAsync(cancellationToken);
            return;
        }

        await background.PublishAsync(new SendInvitation(job.GroupKey, payload.JudgeId, invitation.SendQueuedAt.Value), cancellationToken);
        await messaging.SaveChangesAsync(cancellationToken);
    }
}
