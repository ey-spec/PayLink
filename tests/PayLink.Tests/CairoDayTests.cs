// Logical purpose: Unit tests for the Africa/Cairo day boundaries used by the daily limit.
// Business purpose: The daily limit resets at 00:00 Cairo time, not UTC (D-13, US-22).

using PayLink.Api.Infrastructure.Time;

public class CairoDayTests
{
    [Fact]
    public void Winter_day_starts_at_22_00_UTC_the_evening_before()
    {
        // 18 Dec 2026 12:00 UTC is 14:00 in Cairo (UTC+2).
        var (start, end) = CairoDay.BoundsUtc(new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc));

        Assert.Equal(new DateTime(2026, 12, 17, 22, 0, 0, DateTimeKind.Utc), start);
        Assert.Equal(new DateTime(2026, 12, 18, 22, 0, 0, DateTimeKind.Utc), end);
    }

    [Fact]
    public void The_day_when_summer_time_starts_does_not_throw()
    {
        // Egypt's clock can skip 00:00 on the DST start day. This used to crash naive code.
        var (start, end) = CairoDay.BoundsUtc(new DateTime(2026, 4, 24, 12, 0, 0, DateTimeKind.Utc));

        Assert.True(start < end);
    }
}