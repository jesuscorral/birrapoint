using BirraPoint.Contracts.Organization;

namespace BirraPoint.Organization.Domain;

/// <summary>The registration rule of FR-189: both ends of the window are inside it, counted in Spain's time zone.</summary>
internal static class RegistrationWindow
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Madrid");

    /// <summary>Today's date in <c>Europe/Madrid</c>.</summary>
    public static DateOnly Today(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return DateOnly.FromDateTime(LocalTime(timeProvider.GetUtcNow()));
    }

    /// <summary>The clock time in <c>Europe/Madrid</c>.</summary>
    public static DateTime LocalTime(DateTimeOffset moment) => TimeZoneInfo.ConvertTime(moment, Zone).DateTime;

    /// <summary>The first matching rule wins: closed, upcoming, full, open.</summary>
    public static RegistrationState StateOn(
        DateOnly today, CompetitionState state, DateOnly? start, DateOnly? end, int? entryLimit, int entryCount)
    {
        if (state != CompetitionState.Active || start is null || end is null || today > end)
        {
            return RegistrationState.Closed;
        }

        if (today < start)
        {
            return RegistrationState.Upcoming;
        }

        return entryCount >= entryLimit ? RegistrationState.Full : RegistrationState.Open;
    }
}
