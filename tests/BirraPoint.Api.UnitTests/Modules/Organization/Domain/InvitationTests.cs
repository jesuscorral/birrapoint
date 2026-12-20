using BirraPoint.Organization.Domain;

namespace BirraPoint.Api.UnitTests.Modules.Organization.Domain;

/// <summary>Invitation delivery state and the domain events the background send hangs on (FR-140, FR-141, ADR-0047).</summary>
public sealed class InvitationTests
{
    private static readonly Guid CompetitionId = Guid.NewGuid();

    private static Invitation NewInvitation() => new() { JudgeId = Guid.NewGuid() };

    [Fact]
    public void AFreshInvitationIsPendingAndNotQueued()
    {
        var invitation = NewInvitation();

        Assert.Equal(InvitationStatus.Pending, invitation.Status);
        Assert.Null(invitation.SendQueuedAt);
        Assert.Empty(invitation.DomainEvents);
    }

    [Fact]
    public void QueueSendFromPendingMarksItQueuedAndRaisesTheEvent()
    {
        var invitation = NewInvitation();

        var queued = invitation.QueueSend(CompetitionId);

        Assert.True(queued);
        Assert.NotNull(invitation.SendQueuedAt);
        Assert.Equal([new InvitationSendQueued(CompetitionId, invitation.JudgeId)], invitation.DomainEvents);
    }

    [Fact]
    public void QueueSendTwiceQueuesOnce()
    {
        var invitation = NewInvitation();
        invitation.QueueSend(CompetitionId);
        invitation.ClearDomainEvents();

        var queued = invitation.QueueSend(CompetitionId);

        Assert.False(queued);
        Assert.Empty(invitation.DomainEvents);
    }

    [Theory]
    [InlineData("Sent")]
    [InlineData("Failed")]
    public void QueueSendOnlyAppliesToPendingInvitations(string statusName)
    {
        var invitation = NewInvitation();
        invitation.Status = Enum.Parse<InvitationStatus>(statusName);

        var queued = invitation.QueueSend(CompetitionId);

        Assert.False(queued);
        Assert.Null(invitation.SendQueuedAt);
        Assert.Empty(invitation.DomainEvents);
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Sent")]
    [InlineData("Failed")]
    public void ResendFromAnyStatusGoesBackToPendingQueuedAndRaisesTheEvent(string statusName)
    {
        var invitation = NewInvitation();
        invitation.Status = Enum.Parse<InvitationStatus>(statusName);

        invitation.Resend(CompetitionId);

        Assert.Equal(InvitationStatus.Pending, invitation.Status);
        Assert.NotNull(invitation.SendQueuedAt);
        Assert.Equal([new InvitationSendQueued(CompetitionId, invitation.JudgeId)], invitation.DomainEvents);
    }

    [Fact]
    public void ResendKeepsTheRunningAttemptTotal()
    {
        var invitation = NewInvitation();
        invitation.RecordFailedAttempt("smtp down", isFinal: true);

        invitation.Resend(CompetitionId);

        Assert.Equal(1, invitation.Attempts);
    }

    [Fact]
    public void MarkSentRecordsTheInstantAndClearsTheQueuedMarker()
    {
        var invitation = NewInvitation();
        invitation.QueueSend(CompetitionId);
        var now = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

        invitation.MarkSent(now);

        Assert.Equal(InvitationStatus.Sent, invitation.Status);
        Assert.Equal(now, invitation.SentAt);
        Assert.Null(invitation.SendQueuedAt);
    }

    [Fact]
    public void ANonFinalFailedAttemptCountsAndKeepsTheSendQueued()
    {
        var invitation = NewInvitation();
        invitation.QueueSend(CompetitionId);

        invitation.RecordFailedAttempt("smtp down", isFinal: false);

        Assert.Equal(InvitationStatus.Failed, invitation.Status);
        Assert.Equal(1, invitation.Attempts);
        Assert.Equal("smtp down", invitation.LastError);
        Assert.NotNull(invitation.SendQueuedAt);
    }

    [Fact]
    public void TheFinalFailedAttemptClearsTheQueuedMarker()
    {
        var invitation = NewInvitation();
        invitation.QueueSend(CompetitionId);

        invitation.RecordFailedAttempt("smtp down", isFinal: true);

        Assert.Equal(InvitationStatus.Failed, invitation.Status);
        Assert.Null(invitation.SendQueuedAt);
    }

    [Fact]
    public void ALongErrorIsTruncatedToTheColumnLength()
    {
        var invitation = NewInvitation();

        invitation.RecordFailedAttempt(new string('x', 5000), isFinal: false);

        Assert.Equal(2000, invitation.LastError!.Length);
    }

    [Fact]
    public void RequestingAnAccountRaisesTheEventWithTheCompetition()
    {
        var judge = new Judge { CompetitionId = CompetitionId, Email = "judge@brew.example", DisplayName = "Judge" };

        judge.RequestAccount();

        Assert.Equal([new JudgeAccountRequested(CompetitionId, judge.Id)], judge.DomainEvents);
    }
}
