namespace MagnaFlow.WorkerController.Actions;

/// <summary>
/// A five-field cron expression (docs/specs/concepts/actions.md "Cron"): minute hour day-of-month
/// month day-of-week, read as local wall time. Items are `*`, `n`, `a-b`, `*/s` and `a-b/s`, with
/// names for month and day-of-week; 0 and 7 are both Sunday. When both day fields are restricted a
/// day matches if either does (standard cron). Duplicated, identical but for the namespace, in
/// mf-watch, mf-worker and the cockpit; there is no cron library.
/// </summary>
public sealed class CronExpression
{
    private static readonly string[] MonthNames = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];
    private static readonly string[] DayNames = ["sun", "mon", "tue", "wed", "thu", "fri", "sat"];
    private const int SearchDays = 5 * 366;

    private readonly bool[] _minutes;
    private readonly bool[] _hours;
    private readonly bool[] _daysOfMonth;
    private readonly bool[] _months;
    private readonly bool[] _daysOfWeek;
    private readonly bool _dayOfMonthStar;
    private readonly bool _dayOfWeekStar;

    private CronExpression(bool[] minutes, bool[] hours, bool[] daysOfMonth, bool[] months, bool[] daysOfWeek, bool dayOfMonthStar, bool dayOfWeekStar)
    {
        _minutes = minutes;
        _hours = hours;
        _daysOfMonth = daysOfMonth;
        _months = months;
        _daysOfWeek = daysOfWeek;
        _dayOfMonthStar = dayOfMonthStar;
        _dayOfWeekStar = dayOfWeekStar;
    }

    /// <summary>Parses the expression. On failure, error is `&lt;field&gt; &lt;reason&gt;`, the field-count
    /// message, or `never matches`; callers prefix `cron '&lt;expr&gt;': `.</summary>
    public static bool TryParse(string text, out CronExpression? cron, out string? error)
    {
        cron = null;
        var fields = (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 5)
        {
            error = "needs 5 fields (minute hour day-of-month month day-of-week)";
            return false;
        }

        if (!TryField(fields[0], "minute", 0, 59, null, out var minutes, out error)
            || !TryField(fields[1], "hour", 0, 23, null, out var hours, out error)
            || !TryField(fields[2], "day-of-month", 1, 31, null, out var daysOfMonth, out error)
            || !TryField(fields[3], "month", 1, 12, MonthNames, out var months, out error)
            || !TryField(fields[4], "day-of-week", 0, 7, DayNames, out var daysOfWeek, out error))
            return false;

        if (daysOfWeek[7])
            daysOfWeek[0] = true;
        var candidate = new CronExpression(minutes, hours, daysOfMonth, months, daysOfWeek, fields[2] == "*", fields[4] == "*");
        if (candidate.Next(new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc) is null)
        {
            error = "never matches";
            return false;
        }
        cron = candidate;
        error = null;
        return true;
    }

    /// <summary>The first matching minute strictly after `after`, as local wall time in `zone`;
    /// null when nothing matches within five years.</summary>
    public DateTimeOffset? Next(DateTimeOffset after, TimeZoneInfo zone)
    {
        var start = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(after, zone).DateTime);
        for (var i = 0; i <= SearchDays; i++)
        {
            var day = start.AddDays(i);
            if (!MatchesDay(day))
                continue;
            for (var h = 0; h < 24; h++)
            {
                if (!_hours[h])
                    continue;
                for (var m = 0; m < 60; m++)
                {
                    if (!_minutes[m])
                        continue;
                    var local = day.ToDateTime(new TimeOnly(h, m), DateTimeKind.Unspecified);
                    var instant = new DateTimeOffset(local, zone.GetUtcOffset(local));
                    if (instant > after)
                        return instant;
                }
            }
        }
        return null;
    }

    private bool MatchesDay(DateOnly day)
    {
        if (!_months[day.Month])
            return false;
        var dom = _daysOfMonth[day.Day];
        var dow = _daysOfWeek[(int)day.DayOfWeek];
        if (_dayOfMonthStar || _dayOfWeekStar)
            return dom && dow;
        return dom || dow;
    }

    private static bool TryField(string field, string name, int min, int max, string[]? names, out bool[] set, out string? error)
    {
        set = new bool[max + 1];
        foreach (var item in field.Split(','))
        {
            var range = item;
            var step = 1;
            var slash = item.IndexOf('/');
            if (slash >= 0)
            {
                range = item[..slash];
                if (!int.TryParse(item[(slash + 1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out step))
                {
                    error = $"{name} '{item}' has a step that is not a number";
                    return false;
                }
                if (step < 1)
                {
                    error = $"{name} '{item}' has a step below 1";
                    return false;
                }
            }

            int from, to;
            if (range == "*")
            {
                from = min;
                to = max;
            }
            else
            {
                var dash = range.IndexOf('-');
                if (dash < 0)
                {
                    if (slash >= 0)
                    {
                        error = $"{name} '{item}' is not a valid range";
                        return false;
                    }
                    if (!TryValue(range, name, min, max, names, out from, out error))
                        return false;
                    to = from;
                }
                else
                {
                    if (!TryValue(range[..dash], name, min, max, names, out from, out error)
                        || !TryValue(range[(dash + 1)..], name, min, max, names, out to, out error))
                        return false;
                    if (from > to)
                    {
                        error = $"{name} '{item}' is not a valid range";
                        return false;
                    }
                }
            }

            for (var v = from; v <= to; v += step)
                set[v] = true;
        }
        error = null;
        return true;
    }

    private static bool TryValue(string token, string name, int min, int max, string[]? names, out int value, out string? error)
    {
        error = null;
        if (int.TryParse(token, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out value))
        {
            if (value >= min && value <= max)
                return true;
            error = $"{name} {value} is out of range {min}-{max}";
            return false;
        }
        if (names is not null)
        {
            var index = Array.FindIndex(names, n => string.Equals(n, token, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                value = names == MonthNames ? index + 1 : index;
                return true;
            }
        }
        error = names is null ? $"{name} '{token}' is not a number" : $"{name} '{token}' is not a number or name";
        return false;
    }
}
