using MagnaFlow.MfWatch.Actions;

namespace MagnaFlow.MfWatch.Tests;

public class ActionScheduleTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static readonly DateTimeOffset Now = new(2026, 10, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Started = Now.AddHours(-1);

    private static readonly WatchAction Every10 = new("board", 10, null);
    private static WatchAction At(int h, int m) => new("nightly", null, new TimeOnly(h, m));

    [Fact]
    public void Every_minutes_without_a_run_is_due()
    {
        Assert.True(ActionSchedule.IsDue(Every10, null, Started, Now, Utc));
    }

    [Theory]
    [InlineData(-9, false)]
    [InlineData(-10, true)]
    [InlineData(-30, true)]
    public void Every_minutes_is_due_n_minutes_after_the_last_start(int minutesAgo, bool due)
    {
        Assert.Equal(due, ActionSchedule.IsDue(Every10, Now.AddMinutes(minutesAgo), Started, Now, Utc));
    }

    [Fact]
    public void Every_minutes_next_due_is_the_last_start_plus_n()
    {
        Assert.Equal(Now.AddMinutes(4), ActionSchedule.NextDue(Every10, Now.AddMinutes(-6), Started, Now, Utc));
    }

    [Fact]
    public void Manual_only_is_never_due()
    {
        var manual = new WatchAction("fix", null, null);
        Assert.False(ActionSchedule.IsDue(manual, null, Started, Now, Utc));
        Assert.Null(ActionSchedule.NextDue(manual, null, Started, Now, Utc));
    }

    [Fact]
    public void At_never_run_counts_the_watcher_start_so_a_new_machine_waits()
    {
        // Started at 11:00, nightly at 02:30: the most recent 02:30 is before the start.
        Assert.False(ActionSchedule.IsDue(At(2, 30), null, Started, Now, Utc));
        Assert.Equal(new DateTimeOffset(2026, 10, 14, 2, 30, 0, TimeSpan.Zero),
            ActionSchedule.NextDue(At(2, 30), null, Started, Now, Utc));
    }

    [Fact]
    public void At_never_run_fires_once_the_time_passes_after_the_start()
    {
        // Started at 11:00, at 11:30, now 12:00.
        Assert.True(ActionSchedule.IsDue(At(11, 30), null, Started, Now, Utc));
    }

    [Fact]
    public void At_ran_before_todays_time_is_due()
    {
        Assert.True(ActionSchedule.IsDue(At(10, 0), Now.AddDays(-1), Started, Now, Utc));
    }

    [Fact]
    public void At_ran_after_todays_time_is_not_due_until_tomorrow()
    {
        var ranAt = new DateTimeOffset(2026, 10, 13, 10, 5, 0, TimeSpan.Zero);
        Assert.False(ActionSchedule.IsDue(At(10, 0), ranAt, Started, Now, Utc));
        Assert.Equal(new DateTimeOffset(2026, 10, 14, 10, 0, 0, TimeSpan.Zero),
            ActionSchedule.NextDue(At(10, 0), ranAt, Started, Now, Utc));
    }

    [Fact]
    public void At_later_today_is_not_due_yet()
    {
        var ranYesterday = new DateTimeOffset(2026, 10, 12, 18, 0, 0, TimeSpan.Zero);
        Assert.False(ActionSchedule.IsDue(At(18, 0), ranYesterday, Started, Now, Utc));
        Assert.Equal(new DateTimeOffset(2026, 10, 13, 18, 0, 0, TimeSpan.Zero),
            ActionSchedule.NextDue(At(18, 0), ranYesterday, Started, Now, Utc));
    }

    [Fact]
    public void A_missed_night_catches_up_once()
    {
        var threeNightsAgo = new DateTimeOffset(2026, 10, 10, 2, 30, 0, TimeSpan.Zero);
        Assert.True(ActionSchedule.IsDue(At(2, 30), threeNightsAgo, Started, Now, Utc));

        // It runs now; the next poll is not due again.
        Assert.False(ActionSchedule.IsDue(At(2, 30), Now, Started, Now.AddMinutes(1), Utc));
    }

    [Fact]
    public void At_uses_local_time()
    {
        var amsterdam = TimeZoneInfo.CreateCustomTimeZone("plus2", TimeSpan.FromHours(2), "plus2", "plus2");
        // 12:00 UTC is 14:00 local; at 13:30 local was 11:30 UTC, after the 11:00 start.
        Assert.True(ActionSchedule.IsDue(At(13, 30), null, Started, Now, amsterdam));
        Assert.False(ActionSchedule.IsDue(At(14, 30), null, Started, Now, amsterdam));
    }

    // --- last settled: the later of run_at and skipped_at (a condition skip settles the slot) ---

    private static DateTimeOffset? Settled(string lastYml)
    {
        using var project = new TempProject();
        project.WriteFile(".magnaflow/actions/nightly.last.yml", lastYml);
        return WatchActions.LastSettledAt(project.Root, "nightly");
    }

    [Fact]
    public void A_skip_today_after_the_time_makes_at_wait_until_tomorrow()
    {
        // Ran yesterday at 02:30, skipped today at 02:30; now 12:00.
        var settled = Settled("run_at: 2026-10-12T02:30:00+00:00\nresult: \"ok\"\nskipped_at: 2026-10-13T02:30:05+00:00\nskipped: \"condition\"\n");

        Assert.Equal(new DateTimeOffset(2026, 10, 13, 2, 30, 5, TimeSpan.Zero), settled);
        Assert.False(ActionSchedule.IsDue(At(2, 30), settled, Started, Now, Utc));
        Assert.Equal(new DateTimeOffset(2026, 10, 14, 2, 30, 0, TimeSpan.Zero), ActionSchedule.NextDue(At(2, 30), settled, Started, Now, Utc));
    }

    [Fact]
    public void A_skip_newer_than_the_run_settles_every_minutes()
    {
        var settled = Settled("run_at: 2026-10-13T11:00:00+00:00\nskipped_at: 2026-10-13T11:55:00+00:00\nskipped: \"condition error (exit 2)\"\n");

        Assert.False(ActionSchedule.IsDue(Every10, settled, Started, Now, Utc));
        Assert.Equal(Now.AddMinutes(5), ActionSchedule.NextDue(Every10, settled, Started, Now, Utc));
    }

    [Fact]
    public void Only_run_at_or_only_skipped_at_or_neither()
    {
        Assert.Equal(Now.AddMinutes(-30), Settled("run_at: 2026-10-13T11:30:00+00:00\nresult: \"ok\"\n"));
        Assert.Equal(Now.AddMinutes(-20), Settled("skipped_at: 2026-10-13T11:40:00+00:00\nskipped: \"condition\"\n"));
        Assert.Null(Settled("refused_at: 2026-10-13T11:40:00+00:00\nrefused: \"the working tree is dirty\"\n"));
        Assert.Equal(Now.AddMinutes(-30), Settled("run_at: 2026-10-13T11:30:00+00:00\nskipped_at: 2026-10-13T11:10:00+00:00\n"));
    }

    // 2026-10-11 is a Sunday.
    private static readonly DateTimeOffset Sunday0400 = new(2026, 10, 11, 4, 0, 0, TimeSpan.Zero);

    private static WatchAction Cron(string expression)
    {
        Assert.True(CronExpression.TryParse(expression, out var cron, out var error), error);
        return new WatchAction("weekly", null, null, cron);
    }

    [Fact]
    public void Cron_never_run_is_due_at_its_first_match_after_the_watcher_start()
    {
        Assert.True(ActionSchedule.IsDue(Cron("0 4 * * 0"), null, Sunday0400.AddHours(-1), Sunday0400, Utc));
    }

    [Fact]
    public void Cron_after_this_weeks_run_waits_for_next_week()
    {
        var monday = Sunday0400.AddDays(1);
        Assert.False(ActionSchedule.IsDue(Cron("0 4 * * 0"), Sunday0400, Sunday0400.AddHours(-1), monday, Utc));
        Assert.Equal(Sunday0400.AddDays(7), ActionSchedule.NextDue(Cron("0 4 * * 0"), Sunday0400, Sunday0400.AddHours(-1), monday, Utc));
    }

    [Fact]
    public void Cron_missed_slot_catches_up_once()
    {
        var tuesday = Sunday0400.AddDays(9);
        var twoSundaysAgo = Sunday0400.AddDays(-7);
        Assert.True(ActionSchedule.IsDue(Cron("0 4 * * 0"), twoSundaysAgo, twoSundaysAgo, tuesday, Utc));
        // After that catch-up run, the next one is the coming Sunday.
        Assert.False(ActionSchedule.IsDue(Cron("0 4 * * 0"), tuesday, twoSundaysAgo, tuesday.AddMinutes(1), Utc));
    }
}
