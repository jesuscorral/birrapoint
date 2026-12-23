using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;

namespace BirraPoint.Api.UnitTests.Modules.Organization.Domain;

/// <summary>The registration state computed when a published competition is read (FR-189).</summary>
public sealed class RegistrationWindowTests
{
    private static readonly DateOnly Start = new(2026, 3, 1);
    private static readonly DateOnly End = new(2026, 4, 1);

    [Theory]
    // Past Active, after the end or without a date: closed, whatever else holds.
    [InlineData("2026-03-15", CompetitionState.InEvaluation, null, 0, "Closed")]
    [InlineData("2026-03-15", CompetitionState.Finalized, null, 0, "Closed")]
    [InlineData("2026-04-02", CompetitionState.Active, null, 0, "Closed")]
    [InlineData("2026-02-28", CompetitionState.Active, 1, 1, "Upcoming")]
    // Both ends of the window are inside it.
    [InlineData("2026-03-01", CompetitionState.Active, null, 0, "Open")]
    [InlineData("2026-04-01", CompetitionState.Active, null, 0, "Open")]
    [InlineData("2026-03-15", CompetitionState.Active, 10, 9, "Open")]
    [InlineData("2026-03-15", CompetitionState.Active, 10, 10, "Full")]
    [InlineData("2026-03-15", CompetitionState.Active, 10, 11, "Full")]
    public void StateFollowsTheFirstMatchingRule(string today, CompetitionState state, int? limit, int entries, string expected)
    {
        var day = DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(expected, RegistrationWindow.StateOn(day, state, Start, End, limit, entries).ToString());
    }

    [Fact]
    public void AMissingDateMeansClosed()
    {
        Assert.Equal(RegistrationState.Closed, RegistrationWindow.StateOn(Start, CompetitionState.Active, null, End, null, 0));
        Assert.Equal(RegistrationState.Closed, RegistrationWindow.StateOn(Start, CompetitionState.Active, Start, null, null, 0));
    }

    [Theory]
    // Summer time is UTC+2 and winter time UTC+1: the day changes at midnight in Spain.
    [InlineData("2026-05-31T21:59:00Z", "2026-05-31")]
    [InlineData("2026-05-31T22:00:00Z", "2026-06-01")]
    [InlineData("2026-12-31T22:59:00Z", "2026-12-31")]
    [InlineData("2026-12-31T23:00:00Z", "2027-01-01")]
    public void TodayIsTheDateInMadrid(string utcNow, string expected)
    {
        var clock = new FixedClock(DateTimeOffset.Parse(utcNow, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(expected, RegistrationWindow.Today(clock).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
