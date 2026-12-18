// Logical purpose: Converts "today in Cairo" into UTC start and end instants.
// Business purpose: The daily limit resets at 00:00 Africa/Cairo (D-13). Timestamps are stored in UTC,
//                   so the Cairo day is computed here, in one place, and never guessed elsewhere.

namespace PayLink.Api.Infrastructure.Time;

public static class CairoDay
{
    private static readonly TimeZoneInfo Cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

    // Today's date in Cairo (used for promotion periods).
    public static DateOnly Today(DateTime utcNow) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow, Cairo));

    // [start, end) of the Cairo day that contains utcNow, expressed in UTC.
    public static (DateTime StartUtc, DateTime EndUtc) BoundsUtc(DateTime utcNow) =>
        BoundsUtc(Today(utcNow));

    // [start, end) of a specific Cairo calendar date, expressed in UTC (D-13, US-38).
    public static (DateTime StartUtc, DateTime EndUtc) BoundsUtc(DateOnly cairoDate)
    {
        var startLocal = cairoDate.ToDateTime(TimeOnly.MinValue);
        return (LocalToUtc(startLocal), LocalToUtc(startLocal.AddDays(1)));
    }

    private static DateTime LocalToUtc(DateTime local)
    {
        // IMPORTANT: on the day summer time starts, 00:00 may not exist in Cairo. Without this line the code would throw.
        if (Cairo.IsInvalidTime(local))
        {
            local = local.AddHours(1);
        }

        return TimeZoneInfo.ConvertTimeToUtc(local, Cairo);
    }
}