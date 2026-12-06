using Ideal.Data;
using Xunit;

namespace Ideal.Tests;

public sealed class RecurrenceCalculatorTests
{
    [Fact]
    public void Daily_interval_generates_only_matching_dates()
    {
        var start = new DateTimeOffset(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);
        var results = RecurrenceCalculator.Between(start, start, start.AddDays(6),
            "FREQ=DAILY;INTERVAL=2", TimeZoneInfo.Utc);

        Assert.Equal(new[] { start, start.AddDays(2), start.AddDays(4), start.AddDays(6) }, results);
    }

    [Fact]
    public void Weekly_byday_generates_multiple_days_per_week()
    {
        var start = new DateTimeOffset(2026, 1, 5, 9, 0, 0, TimeSpan.Zero); // Monday
        var results = RecurrenceCalculator.Between(start, start, start.AddDays(9),
            "FREQ=WEEKLY;BYDAY=MO,WE", TimeZoneInfo.Utc);

        Assert.Equal(new[] { start, start.AddDays(2), start.AddDays(7), start.AddDays(9) }, results);
    }

    [Fact]
    public void Monthly_schedule_clamps_month_end_without_drifting()
    {
        var start = new DateTimeOffset(2026, 1, 31, 9, 0, 0, TimeSpan.Zero);
        var results = RecurrenceCalculator.Between(start, start, start.AddMonths(3),
            "FREQ=MONTHLY", TimeZoneInfo.Utc);

        Assert.Equal(new[]
        {
            start,
            new DateTimeOffset(2026, 2, 28, 9, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 3, 31, 9, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 4, 30, 9, 0, 0, TimeSpan.Zero)
        }, results);
    }

    [Fact]
    public void Yearly_leap_day_clamps_non_leap_years()
    {
        var start = new DateTimeOffset(2024, 2, 29, 8, 0, 0, TimeSpan.Zero);
        var results = RecurrenceCalculator.Between(start, start, start.AddYears(4),
            "FREQ=YEARLY", TimeZoneInfo.Utc);

        Assert.Equal(new[]
        {
            start,
            new DateTimeOffset(2025, 2, 28, 8, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 2, 28, 8, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2027, 2, 28, 8, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2028, 2, 29, 8, 0, 0, TimeSpan.Zero)
        }, results);
    }

    [Fact]
    public void Count_and_until_bound_the_generated_series()
    {
        var start = new DateTimeOffset(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);
        var counted = RecurrenceCalculator.Between(start, start, start.AddDays(10),
            "FREQ=DAILY;COUNT=3", TimeZoneInfo.Utc);
        Assert.Equal(3, counted.Count);

        var until = RecurrenceCalculator.Between(start, start, start.AddDays(10),
            "FREQ=DAILY;UNTIL=20260103T090000Z", TimeZoneInfo.Utc);
        Assert.Equal(new[] { start, start.AddDays(1), start.AddDays(2) }, until);
    }

    [Fact]
    public void Daylight_saving_gap_moves_to_first_valid_local_minute()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var startLocal = new DateTime(2026, 3, 7, 2, 30, 0, DateTimeKind.Unspecified);
        var start = new DateTimeOffset(startLocal, TimeSpan.FromHours(-5)).ToUniversalTime();
        var results = RecurrenceCalculator.Between(start, start, start.AddDays(2),
            "FREQ=DAILY", zone);

        Assert.Equal(3, results.Count);
        var shiftedLocal = TimeZoneInfo.ConvertTime(results[1], zone);
        Assert.Equal(new TimeSpan(3, 0, 0), shiftedLocal.TimeOfDay);
    }

    [Fact]
    public void Ambiguous_fall_back_time_uses_the_earlier_utc_instant_once()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var startLocal = new DateTime(2026, 10, 31, 1, 30, 0, DateTimeKind.Unspecified);
        var start = new DateTimeOffset(startLocal, TimeSpan.FromHours(-4)).ToUniversalTime();
        var results = RecurrenceCalculator.Between(start, start, start.AddDays(3),
            "FREQ=DAILY", zone);

        Assert.Equal(3, results.Count);
        Assert.Equal(start.AddDays(1), results[1]);
        Assert.Equal(TimeSpan.FromHours(-4), zone.GetUtcOffset(results[1]));
    }

    [Theory]
    [InlineData("FREQ=HOURLY")]
    [InlineData("FREQ=DAILY;INTERVAL=0")]
    [InlineData("FREQ=DAILY;COUNT=2;UNTIL=20260103T090000Z")]
    [InlineData("FREQ=MONTHLY;BYDAY=MO")]
    [InlineData("FREQ=WEEKLY;BYDAY=XX")]
    public void Unsupported_or_invalid_rules_are_rejected(string rule)
    {
        var start = new DateTimeOffset(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);
        Assert.Throws<FormatException>(() =>
            RecurrenceCalculator.Between(start, start, start.AddDays(10), rule, TimeZoneInfo.Utc));
    }
}
