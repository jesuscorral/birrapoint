using BirraPoint.Publication.Domain;

namespace BirraPoint.Api.UnitTests.Modules.Publication.Domain;

/// <summary>Per-participant delivery status of the result email and the retry rule (FR-137, ADR-0047).</summary>
public sealed class ResultEmailDeliveryTests
{
    private static readonly Guid CompetitionId = Guid.NewGuid();

    private static ResultEmailDelivery NewDelivery() => ResultEmailDelivery.Create(CompetitionId, Guid.NewGuid());

    private static ResultEmailDelivery FailedDelivery()
    {
        var delivery = NewDelivery();
        delivery.StartAttempt();
        delivery.RecordFailedAttempt("smtp down", isFinal: true);
        return delivery;
    }

    [Fact]
    public void AFreshDeliveryIsPendingWithNoAttempts()
    {
        var participantId = Guid.NewGuid();

        var delivery = ResultEmailDelivery.Create(CompetitionId, participantId);

        Assert.Equal(CompetitionId, delivery.CompetitionId);
        Assert.Equal(participantId, delivery.ParticipantId);
        Assert.Equal(DispatchStatus.Pending, delivery.Status);
        Assert.Equal(0, delivery.Attempts);
        Assert.Null(delivery.LastError);
        Assert.Null(delivery.SentAt);
        Assert.Empty(delivery.DomainEvents);
    }

    [Fact]
    public void AnAttemptRunsThenCompletesWithTheSentTime()
    {
        var delivery = NewDelivery();
        var now = DateTimeOffset.UtcNow;

        delivery.StartAttempt();
        Assert.Equal(DispatchStatus.Running, delivery.Status);

        delivery.MarkCompleted(now);
        Assert.Equal(DispatchStatus.Completed, delivery.Status);
        Assert.Equal(now, delivery.SentAt);
    }

    [Fact]
    public void ARedeliveredMessageMayStartAgainWhileRunning()
    {
        var delivery = NewDelivery();
        delivery.StartAttempt();

        delivery.StartAttempt();

        Assert.Equal(DispatchStatus.Running, delivery.Status);
    }

    [Fact]
    public void ANonFinalFailedAttemptGoesBackToPendingAndCountsTheAttempt()
    {
        var delivery = NewDelivery();
        delivery.StartAttempt();

        delivery.RecordFailedAttempt("smtp down", isFinal: false);

        Assert.Equal(DispatchStatus.Pending, delivery.Status);
        Assert.Equal(1, delivery.Attempts);
        Assert.Equal("smtp down", delivery.LastError);
    }

    [Fact]
    public void TheFinalFailedAttemptIsFailed()
    {
        var delivery = FailedDelivery();

        Assert.Equal(DispatchStatus.Failed, delivery.Status);
        Assert.Equal(1, delivery.Attempts);
    }

    [Fact]
    public void TheLastErrorIsTruncatedToTheColumnLength()
    {
        var delivery = NewDelivery();
        delivery.StartAttempt();

        delivery.RecordFailedAttempt(new string('x', 3000), isFinal: false);

        Assert.Equal(2000, delivery.LastError!.Length);
    }

    [Fact]
    public void RetryFromFailedResetsTheRoundAndRaisesTheEvent()
    {
        var delivery = FailedDelivery();

        var retried = delivery.Retry();

        Assert.True(retried);
        Assert.Equal(DispatchStatus.Pending, delivery.Status);
        Assert.Equal(0, delivery.Attempts);
        Assert.Null(delivery.LastError);
        Assert.Equal([new ResultEmailRetryRequested(CompetitionId, delivery.ParticipantId)], delivery.DomainEvents);
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Running")]
    [InlineData("Completed")]
    public void RetryOnlyActsOnAFailedDelivery(string statusName)
    {
        var delivery = NewDelivery();
        switch (statusName)
        {
            case "Running":
                delivery.StartAttempt();
                break;
            case "Completed":
                delivery.StartAttempt();
                delivery.MarkCompleted(DateTimeOffset.UtcNow);
                break;
        }

        var retried = delivery.Retry();

        Assert.False(retried);
        Assert.Equal(Enum.Parse<DispatchStatus>(statusName), delivery.Status);
        Assert.Empty(delivery.DomainEvents);
    }

    [Fact]
    public void ACompletedDeliveryIsTerminal()
    {
        var delivery = NewDelivery();
        delivery.StartAttempt();
        delivery.MarkCompleted(DateTimeOffset.UtcNow);

        Assert.Throws<InvalidOperationException>(delivery.StartAttempt);
        Assert.Throws<InvalidOperationException>(() => delivery.RecordFailedAttempt("late", isFinal: false));
    }

    [Fact]
    public void AFailedDeliveryCannotStartAnAttemptWithoutRetry()
    {
        var delivery = FailedDelivery();

        Assert.Throws<InvalidOperationException>(delivery.StartAttempt);
    }
}
