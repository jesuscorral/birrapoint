using BirraPoint.Common.Messaging;

namespace BirraPoint.Api.UnitTests.Common.Messaging;

/// <summary>A background consumer counts attempts from the library's zero-based retry counter and knows when the configured
/// number of attempts is spent (FR-135, ADR-0047).</summary>
public sealed class BackgroundAttemptTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(4, 5)]
    public void TheAttemptNumberIsTheRetryCounterPlusOne(int retryAttempt, int expectedNumber) =>
        Assert.Equal(expectedNumber, BackgroundAttempt.From(retryAttempt, attempts: 5).Number);

    [Theory]
    [InlineData(0, 3, false)]
    [InlineData(1, 3, false)]
    [InlineData(2, 3, true)]
    [InlineData(3, 3, true)]
    [InlineData(0, 1, true)]
    public void TheAttemptIsFinalOnceItReachesTheConfiguredAttempts(int retryAttempt, int attempts, bool expectedFinal) =>
        Assert.Equal(expectedFinal, BackgroundAttempt.From(retryAttempt, attempts).IsFinal);

    [Fact]
    public void ANegativeRetryCounterIsRejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => BackgroundAttempt.From(-1, attempts: 3));

    [Fact]
    public void AnAttemptCountBelowOneIsRejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => BackgroundAttempt.From(0, attempts: 0));
}
