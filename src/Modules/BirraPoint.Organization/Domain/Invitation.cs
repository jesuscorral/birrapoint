using BirraPoint.Common.Domain;

namespace BirraPoint.Organization.Domain;

/// <summary>Per-recipient invitation delivery state (R-10, FR-016). The send itself runs as a background message
/// (FR-140): <see cref="SendQueuedAt"/> is the marker that one is on its way, so overlapping notifies never queue the same
/// invitation twice.</summary>
internal class Invitation : Entity
{
    private const int LastErrorMaxLength = 2000; // matches InvitationConfiguration.LastError

    public Guid JudgeId { get; set; }

    public InvitationStatus Status { get; set; } = InvitationStatus.Pending;

    public int Attempts { get; set; }

    /// <summary>Last SMTP failure, if any.</summary>
    public string? LastError { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    /// <summary>When the send was queued; cleared on success and on the final failed attempt. Not exposed by the API.</summary>
    public DateTimeOffset? SendQueuedAt { get; private set; }

    /// <summary>Queues the first send (Notify). Only a <see cref="InvitationStatus.Pending"/> invitation with no send already
    /// queued qualifies; otherwise nothing happens and <c>false</c> is returned.</summary>
    public bool QueueSend(Guid competitionId)
    {
        if (Status != InvitationStatus.Pending || SendQueuedAt is not null)
        {
            return false;
        }

        SendQueuedAt = DateTimeOffset.UtcNow;
        Raise(new InvitationSendQueued(competitionId, JudgeId));
        return true;
    }

    /// <summary>Queues another send whatever the current status (ResendInvitation). The attempt total keeps running; only the
    /// delivery status restarts.</summary>
    public void Resend(Guid competitionId)
    {
        Status = InvitationStatus.Pending;
        SendQueuedAt = DateTimeOffset.UtcNow;
        Raise(new InvitationSendQueued(competitionId, JudgeId));
    }

    public void MarkSent(DateTimeOffset now)
    {
        Status = InvitationStatus.Sent;
        SentAt = now;
        SendQueuedAt = null;
    }

    /// <summary>Counts a failed delivery attempt. Every attempt shows <see cref="InvitationStatus.Failed"/>; the final one also
    /// clears the queued marker so the send can be queued again.</summary>
    public void RecordFailedAttempt(string error, bool isFinal)
    {
        ArgumentNullException.ThrowIfNull(error);
        Attempts++;
        LastError = error.Length > LastErrorMaxLength ? error[..LastErrorMaxLength] : error;
        Status = InvitationStatus.Failed;
        if (isFinal)
        {
            SendQueuedAt = null;
        }
    }
}
