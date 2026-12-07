using MagnaFlow.MfWatch.Actions;

namespace MagnaFlow.MfWatch.Tests;

/// <summary>The cron parser and its next match (docs/specs/concepts/actions.md#cron).</summary>
public class CronExpressionTests
{
    // A portable zone like Europe/Amsterdam: +01:00, +02:00 from the last Sunday of March 02:00
    // to the last Sunday of October 03:00.
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone(
        "Test/Amsterdam", TimeSpan.FromHours(1), "Test/Amsterdam", "CET", "CEST",
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday)),
        ]);

    private static CronExpression Parse(string text)
    {
        Assert.True(CronExpression.TryParse(text, out var cron, out var error), error);
        return cron!;
    }

    private static string Error(string text)
    {
        Assert.False(CronExpression.TryParse(text, out var cron, out var error));
        Assert.Null(cron);
        return error!;
    }

    /// <summary>A local wall time in the test zone.</summary>
    private static DateTimeOffset Local(int y, int mo, int d, int h, int mi)
    {
        var local = new DateTime(y, mo, d, h, mi, 0, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, Zone.GetUtcOffset(local));
    }

    [Theory]
    [InlineData("* * * * *")]
    [InlineData("5 4 * * *")]
    [InlineData("1,3,5 * * * *")]
    [InlineData("1-5 * * * *")]
    [InlineData("*/15 * * * *")]
    [InlineData("0 9-17/2 * * *")]
    [InlineData("0 4 * * mon-fri")]
    [InlineData("0 4 1 JAN *")]
    [InlineData("0 4 * * 0")]
    [InlineData("0 4 * * 7")]
    [InlineData("0 0 29 2 *")]
    [InlineData("  0   4 * *  sun ")]
    public void Valid_expressions_parse(string text) => Parse(text);

    [Theory]
    [InlineData("* * * *", "needs 5 fields (minute hour day-of-month month day-of-week)")]
    [InlineData("0 * * * * *", "needs 5 fields (minute hour day-of-month month day-of-week)")]
    [InlineData("@daily", "needs 5 fields (minute hour day-of-month month day-of-week)")]
    [InlineData("60 * * * *", "minute 60 is out of range 0-59")]
    [InlineData("* 24 * * *", "hour 24 is out of range 0-23")]
    [InlineData("* * 0 * *", "day-of-month 0 is out of range 1-31")]
    [InlineData("* * * 13 *", "month 13 is out of range 1-12")]
    [InlineData("* * * * 8", "day-of-week 8 is out of range 0-7")]
    [InlineData("* * * * 9", "day-of-week 9 is out of range 0-7")]
    [InlineData("*/0 * * * *", "minute '*/0' has a step below 1")]
    [InlineData("* 5-2 * * *", "hour '5-2' is not a valid range")]
    [InlineData("* * * foo *", "month 'foo' is not a number or name")]
    [InlineData("* * ? * *", "day-of-month '?' is not a number")]
    [InlineData("* * L * *", "day-of-month 'L' is not a number")]
    [InlineData("* * * * 1#2", "day-of-week '1#2' is not a number or name")]
    [InlineData("* * 15W * *", "day-of-month '15W' is not a number")]
    [InlineData("5/2 * * * *", "minute '5/2' is not a valid range")]
    [InlineData("0 0 31 2 *", "never matches")]
    public void Invalid_expressions_name_the_field(string text, string error) => Assert.Equal(error, Error(text));

    [Fact]
    public void Sunday_and_seven_are_the_same_day()
    {
        var wednesday = Local(2026, 12, 9, 12, 0);
        Assert.Equal(Parse("0 4 * * 0").Next(wednesday, Zone), Parse("0 4 * * 7").Next(wednesday, Zone));
        Assert.Equal(Parse("0 4 * * 0").Next(wednesday, Zone), Parse("0 4 * * SUN").Next(wednesday, Zone));
    }

    [Fact]
    public void Weekly_from_wednesday_is_the_coming_sunday()
    {
        Assert.Equal(Local(2026, 12, 13, 4, 0), Parse("0 4 * * 0").Next(Local(2026, 12, 9, 12, 0), Zone));
    }

    [Fact]
    public void Weekly_from_its_own_match_is_the_next_week()
    {
        Assert.Equal(Local(2026, 12, 20, 4, 0), Parse("0 4 * * 0").Next(Local(2026, 12, 13, 4, 0), Zone));
    }

    [Fact]
    public void A_step_gives_the_next_quarter_hour()
    {
        Assert.Equal(Local(2026, 12, 9, 10, 15), Parse("*/15 * * * *").Next(Local(2026, 12, 9, 10, 7), Zone));
    }

    [Fact]
    public void Range_with_step_and_names()
    {
        // Friday 18:00 → hours 9,11,…,17 on mon-fri: Monday 09:00.
        Assert.Equal(Local(2026, 12, 14, 9, 0), Parse("0 9-17/2 * * mon-fri").Next(Local(2026, 12, 11, 18, 0), Zone));
        Assert.Equal(Local(2026, 12, 11, 15, 0), Parse("0 9-17/2 * * mon-fri").Next(Local(2026, 12, 11, 14, 0), Zone));
    }

    [Fact]
    public void Both_day_fields_restricted_match_either()
    {
        var cron = Parse("0 0 1 * 1");
        // From Tuesday 2026-12-01 00:00 (the 1st itself is past): Monday 7 Dec, then 14, 21, 28, then Fri 1 Jan.
        var t = Local(2026, 12, 1, 0, 0);
        var matches = new List<DateTimeOffset>();
        for (var i = 0; i < 5; i++)
        {
            t = cron.Next(t, Zone)!.Value;
            matches.Add(t);
        }
        Assert.Equal(
            [Local(2026, 12, 7, 0, 0), Local(2026, 12, 14, 0, 0), Local(2026, 12, 21, 0, 0), Local(2026, 12, 28, 0, 0), Local(2027, 1, 1, 0, 0)],
            matches);
    }

    [Fact]
    public void Only_day_of_week_restricted_matches_only_those_days()
    {
        // From Monday 28 Dec: the 1st of January (a Friday) does not count.
        Assert.Equal(Local(2027, 1, 4, 0, 0), Parse("0 0 * * 1").Next(Local(2026, 12, 28, 0, 0), Zone));
    }

    [Fact]
    public void Year_rollover()
    {
        Assert.Equal(Local(2027, 1, 1, 0, 0), Parse("0 0 1 1 *").Next(Local(2026, 12, 31, 12, 0), Zone));
    }

    [Fact]
    public void Leap_day_waits_for_the_leap_year()
    {
        Assert.Equal(Local(2028, 2, 29, 0, 0), Parse("0 0 29 2 *").Next(Local(2026, 12, 9, 0, 0), Zone));
    }

    [Fact]
    public void A_summer_time_match_has_the_summer_offset()
    {
        var next = Parse("0 4 * * 0").Next(Local(2026, 7, 1, 0, 0), Zone)!.Value;
        Assert.Equal(TimeSpan.FromHours(2), next.Offset);
        Assert.Equal(new DateTime(2026, 7, 5, 4, 0, 0), next.DateTime);
    }
}
