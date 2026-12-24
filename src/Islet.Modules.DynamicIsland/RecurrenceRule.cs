// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// How a calendar event repeats: an RRULE from RFC 5545, and the dates it comes to.
///
/// Works in wall-clock time and knows nothing about zones. "Every Monday at nine" is
/// nine on both sides of a clock change, so the dates are worked out as written and
/// only turned into moments afterwards.
///
/// Days, weeks, months and years, with everything calendar programs write for those.
/// A rule it does not know — hourly, or by week number — is refused whole by
/// <see cref="TryParse"/> rather than guessed at: an event on the wrong day is worse
/// than one the settings page says it could not read.
/// </summary>
internal sealed class RecurrenceRule
{
    private enum Every { Day, Week, Month, Year }

    /// <summary>A weekday, and which one of the month or year. Zero is all of them.</summary>
    private readonly record struct Weekday(int Ordinal, DayOfWeek Day);

    private Every _every;
    private int _interval = 1;
    private DayOfWeek _weekStart = DayOfWeek.Monday;
    private List<Weekday> _days = [];
    private List<int> _monthDays = [];
    private List<int> _months = [];
    private List<int> _positions = [];

    /// <summary>How many times in all, counting the first. Null for no limit.</summary>
    internal int? Count { get; private set; }

    /// <summary>The last moment it may happen, as written: see <see cref="UntilIsUtc"/>.</summary>
    internal DateTime? Until { get; private set; }

    /// <summary>Whether <see cref="Until"/> is UTC, or the event's own wall clock.</summary>
    internal bool UntilIsUtc { get; private set; }

    private RecurrenceRule() { }

    internal static RecurrenceRule? TryParse(string text, DateTime start)
    {
        var rule = new RecurrenceRule();
        var known = false;

        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var equals = part.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0) return null;

            var value = part[(equals + 1)..].ToUpperInvariant();

            switch (part[..equals].ToUpperInvariant())
            {
                case "FREQ":
                    known = true;
                    switch (value)
                    {
                        case "DAILY": rule._every = Every.Day; break;
                        case "WEEKLY": rule._every = Every.Week; break;
                        case "MONTHLY": rule._every = Every.Month; break;
                        case "YEARLY": rule._every = Every.Year; break;
                        default: return null;
                    }

                    break;

                case "INTERVAL":
                    if (!Number(value, 1, 10_000, out rule._interval)) return null;
                    break;

                case "COUNT":
                    if (!Number(value, 1, int.MaxValue, out var count)) return null;
                    rule.Count = count;
                    break;

                case "UNTIL":
                    if (CalendarFile.ParseWhen(value) is not { } until) return null;

                    // A date with no time means all of that day.
                    rule.Until = until.IsDate ? until.Value.AddDays(1).AddTicks(-1) : until.Value;
                    rule.UntilIsUtc = until.IsUtc;
                    break;

                case "WKST":
                    if (DayFrom(value) is not { } first) return null;
                    rule._weekStart = first;
                    break;

                case "BYDAY":
                    if (!rule.ReadDays(value)) return null;
                    break;

                case "BYMONTHDAY":
                    if (!Numbers(value, -31, 31, out rule._monthDays)) return null;
                    break;

                case "BYMONTH":
                    if (!Numbers(value, 1, 12, out rule._months)) return null;
                    break;

                case "BYSETPOS":
                    if (!Numbers(value, -366, 366, out rule._positions)) return null;
                    break;

                // Some programs spell out the start time again. Saying the same thing
                // twice is fine; anything else is several a day, which this is not for.
                case "BYHOUR" when value == Text(start.Hour):
                case "BYMINUTE" when value == Text(start.Minute):
                case "BYSECOND" when value == Text(start.Second):
                    break;

                default:
                    if (part.StartsWith("X-", StringComparison.OrdinalIgnoreCase)) break;
                    return null;
            }
        }

        // "The second Tuesday" means nothing in a day or a week.
        if (rule._every is Every.Day or Every.Week && rule._days.Exists(d => d.Ordinal != 0)) return null;

        return known ? rule : null;
    }

    /// <summary>
    /// Every date from <paramref name="start"/> up to <paramref name="last"/>, in order.
    /// The start is always one of them, whether or not it fits the rule, because it is
    /// the one date the file states outright.
    /// </summary>
    internal IEnumerable<DateTime> From(DateTime start, DateTime last)
    {
        if (start > last) yield break;

        yield return start;
        var given = 1;

        for (long n = 0; ; n++)
        {
            if (Period(start, n * _interval) is not { } period || period > last) yield break;

            foreach (var day in Pick(Days(period, start)))
            {
                var when = day.Date + start.TimeOfDay;
                if (when <= start) continue;
                if (when > last || given >= Count) yield break;

                given++;
                yield return when;
            }
        }
    }

    /// <summary>The first day of the nth day, week, month or year. Null past the end of the calendar.</summary>
    private DateTime? Period(DateTime start, long n)
    {
        // Far enough that no calendar reaches it, and near enough that the arithmetic
        // below cannot run off the end of DateTime.
        const int end = 9000;

        var date = start.Date;
        switch (_every)
        {
            case Every.Day:
                return n < 3_000_000 && date.AddDays(n) is { Year: < end } day ? day : null;

            case Every.Week:
                var back = ((int)date.DayOfWeek - (int)_weekStart + 7) % 7;
                if (date.Ticks < TimeSpan.TicksPerDay * 7) return null;
                return n < 400_000 && date.AddDays((n * 7) - back) is { Year: < end } week ? week : null;

            case Every.Month:
                var months = (date.Year * 12L) + date.Month - 1 + n;
                return months / 12 < end ? new DateTime((int)(months / 12), (int)(months % 12) + 1, 1) : null;

            default:
                return date.Year + n < end ? new DateTime((int)(date.Year + n), 1, 1) : null;
        }
    }

    /// <summary>The days this rule picks out of one period, in order and without repeats.</summary>
    private IEnumerable<DateTime> Days(DateTime period, DateTime start)
    {
        switch (_every)
        {
            case Every.Day:
                return InMonths(period) && OnMonthDay(period) && OnWeekday(period) ? [period] : [];

            case Every.Week:
                return Enumerable.Range(0, 7)
                    .Select(i => period.AddDays(i))
                    .Where(d => InMonths(d) &&
                                (_days.Count > 0 ? OnWeekday(d) : d.DayOfWeek == start.DayOfWeek));

            case Every.Month:
                return InMonths(period) ? Month(period, start) : [];

            default:
                if (_months.Count > 0)
                    return _months.Order().SelectMany(m => Month(new DateTime(period.Year, m, 1), start));

                if (_monthDays.Count > 0)
                    return Enumerable.Range(1, 12).SelectMany(m => Month(new DateTime(period.Year, m, 1), start));

                if (_days.Count > 0) return Matching(period, period.AddYears(1));

                return start.Day <= DateTime.DaysInMonth(period.Year, start.Month)
                    ? [new DateTime(period.Year, start.Month, start.Day)]
                    : [];
        }
    }

    private IEnumerable<DateTime> Month(DateTime first, DateTime start)
    {
        if (_days.Count > 0) return Matching(first, first.AddMonths(1)).Where(OnMonthDay);

        var length = DateTime.DaysInMonth(first.Year, first.Month);
        if (_monthDays.Count > 0)
            return Enumerable.Range(0, length).Select(i => first.AddDays(i)).Where(OnMonthDay);

        // A month with no 31st is skipped, not rounded: that is what the standard says
        // and what every calendar program does.
        return start.Day <= length ? [first.AddDays(start.Day - 1)] : [];
    }

    /// <summary>The weekdays asked for between two dates: all of them, or the nth from either end.</summary>
    private SortedSet<DateTime> Matching(DateTime from, DateTime to)
    {
        var found = new SortedSet<DateTime>();

        foreach (var wanted in _days)
        {
            var first = from.AddDays(((int)wanted.Day - (int)from.DayOfWeek + 7) % 7);
            var last = to.AddDays(-1);
            last = last.AddDays(-(((int)last.DayOfWeek - (int)wanted.Day + 7) % 7));

            if (wanted.Ordinal == 0)
            {
                for (var d = first; d < to; d = d.AddDays(7)) found.Add(d);
                continue;
            }

            var day = wanted.Ordinal > 0
                ? first.AddDays((wanted.Ordinal - 1) * 7)
                : last.AddDays((wanted.Ordinal + 1) * 7);

            if (day >= from && day < to) found.Add(day);
        }

        return found;
    }

    /// <summary>BYSETPOS: the nth of what the rest of the rule picked, from either end.</summary>
    private IEnumerable<DateTime> Pick(IEnumerable<DateTime> days)
    {
        if (_positions.Count == 0) return days;

        var all = days.ToList();
        return _positions
            .Select(p => p > 0 ? p - 1 : all.Count + p)
            .Where(i => i >= 0 && i < all.Count)
            .Distinct()
            .Order()
            .Select(i => all[i]);
    }

    private bool InMonths(DateTime day) => _months.Count == 0 || _months.Contains(day.Month);

    private bool OnWeekday(DateTime day) => _days.Count == 0 || _days.Exists(d => d.Day == day.DayOfWeek);

    private bool OnMonthDay(DateTime day) =>
        _monthDays.Count == 0 ||
        _monthDays.Contains(day.Day) ||
        _monthDays.Contains(day.Day - DateTime.DaysInMonth(day.Year, day.Month) - 1);

    private bool ReadDays(string value)
    {
        foreach (var item in value.Split(','))
        {
            if (item.Length < 2 || DayFrom(item[^2..]) is not { } day) return false;

            var ordinal = 0;
            if (item.Length > 2 && !Number(item[..^2], -53, 53, out ordinal)) return false;
            if (item.Length > 2 && ordinal == 0) return false;

            _days.Add(new Weekday(ordinal, day));
        }

        return _days.Count > 0;
    }

    private static DayOfWeek? DayFrom(string name) => name switch
    {
        "MO" => DayOfWeek.Monday,
        "TU" => DayOfWeek.Tuesday,
        "WE" => DayOfWeek.Wednesday,
        "TH" => DayOfWeek.Thursday,
        "FR" => DayOfWeek.Friday,
        "SA" => DayOfWeek.Saturday,
        "SU" => DayOfWeek.Sunday,
        _ => null,
    };

    private static bool Number(string text, int least, int most, out int number) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number) &&
        number >= least && number <= most;

    private static bool Numbers(string text, int least, int most, out List<int> numbers)
    {
        numbers = [];
        foreach (var item in text.Split(','))
        {
            if (!Number(item, least, most, out var number) || number == 0) return false;
            numbers.Add(number);
        }

        return true;
    }

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}
