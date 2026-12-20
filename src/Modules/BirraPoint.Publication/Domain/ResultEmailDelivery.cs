using BirraPoint.Common.Domain;

namespace BirraPoint.Publication.Domain;

/// <summary>
/// Delivery status of one participant's result email (FR-041, FR-137): the record behind <c>GET /dispatch</c>, unique per
/// competition and participant. <see cref="Status"/> goes <c>Pending → Running → Completed</c>; a failed attempt returns it to
/// <c>Pending</c> and the final one sets <c>Failed</c>, from which only <see cref="Retry"/> leads back.
/// </summary>
internal class ResultEmailDelivery : Entity
{
    private const int LastErrorMaxLength = 2000; // matches ResultEmailDeliveryConfiguration.LastError

    public Guid CompetitionId { get; private set; }

    public Guid ParticipantId { get; private set; }

    public DispatchStatus Status { get; private set; } = DispatchStatus.Pending;

    /// <summary>Failed attempts of the current round; <see cref="Retry"/> starts a new round.</summary>
    public int Attempts { get; private set; }

    public string? LastError { get; private set; }

    public DateTimeOffset? SentAt { get; private set; }

    public static ResultEmailDelivery Create(Guid competitionId, Guid participantId) =>
        new() { CompetitionId = competitionId, ParticipantId = participantId };

    /// <summary>Marks an attempt as running. A redelivered message finds it already running and proceeds; a completed or
    /// failed delivery cannot run again (a failed one only through <see cref="Retry"/>).</summary>
    public void StartAttempt()
    {
        if (Status is not (DispatchStatus.Pending or DispatchStatus.Running))
        {
            throw new InvalidOperationException($"A {Status} result email cannot start an attempt.");
        }

        Status = DispatchStatus.Running;
    }

    public void MarkCompleted(DateTimeOffset now)
    {
        if (Status is not (DispatchStatus.Pending or DispatchStatus.Running))
        {
            throw new InvalidOperationException($"A {Status} result email cannot be completed.");
        }

        Status = DispatchStatus.Completed;
        SentAt = now;
    }

    /// <summary>Counts a failed attempt: back to <c>Pending</c> for the next retry, or <c>Failed</c> when it was the last.</summary>
    public void RecordFailedAttempt(string error, bool isFinal)
    {
        ArgumentNullException.ThrowIfNull(error);
        if (Status is DispatchStatus.Completed or DispatchStatus.Failed)
        {
            throw new InvalidOperationException($"A {Status} result email cannot record a failed attempt.");
        }

        Attempts++;
        LastError = error.Length > LastErrorMaxLength ? error[..LastErrorMaxLength] : error;
        Status = isFinal ? DispatchStatus.Failed : DispatchStatus.Pending;
    }

    /// <summary>Starts a new round for a <c>Failed</c> delivery and raises <see cref="ResultEmailRetryRequested"/>; any other
    /// status is left alone (a completed one would send the email twice, a running one may still be sending) and
    /// <c>false</c> is returned. Only a final failure can be retried, so no earlier message is still retrying and none needs
    /// to be superseded.</summary>
    public bool Retry()
    {
        if (Status != DispatchStatus.Failed)
        {
            return false;
        }

        Status = DispatchStatus.Pending;
        Attempts = 0;
        LastError = null;
        Raise(new ResultEmailRetryRequested(CompetitionId, ParticipantId));
        return true;
    }
}
