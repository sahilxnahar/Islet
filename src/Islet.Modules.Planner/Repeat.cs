// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Planner;

internal enum Every
{
    Day = 0,
    Week,
    Month,
    Year,
}

/// <summary>Days of the week. A set, so that two of them compare as they should; in the file it reads "Monday, Thursday".</summary>
[Flags]
internal enum Weekdays
{
    None = 0,
    Sunday = 1,
    Monday = 2,
    Tuesday = 4,
    Wednesday = 8,
    Thursday = 16,
    Friday = 32,
    Saturday = 64,

    Workdays = Monday | Tuesday | Wednesday | Thursday | Friday,
    Weekend = Saturday | Sunday,
    All = Workdays | Weekend,
}

/// <summary>
/// How something comes round again. Every day, on days of the week, every month or every
/// year, and nothing cleverer: a list that needs "every third Tuesday" needs a calendar.
/// </summary>
/// <param name="On">For a week.</param>
/// <param name="Day">The day of the month, for a month and a year. It stays 31 through February.</param>
/// <param name="Month">For a year.</param>
internal sealed record Repeat(Every Every, Weekdays On = Weekdays.None, int Day = 0, int Month = 0)
{
    internal static Weekdays Flag(DayOfWeek day) => (Weekdays)(1 << (int)day);

    /// <summary>The first one after a day, never that day itself.</summary>
    internal DateOnly NextAfter(DateOnly day)
    {
        switch (Every)
        {
            case Every.Week:
                for (var ahead = 1; ahead <= 7; ahead++)
                {
                    if (On.HasFlag(Flag(day.AddDays(ahead).DayOfWeek))) return day.AddDays(ahead);
                }

                return day.AddDays(7);

            case Every.Month:
                var month = InMonth(day.Year, day.Month);
                if (month > day) return month;
                var next = new DateOnly(day.Year, day.Month, 1).AddMonths(1);
                return InMonth(next.Year, next.Month);

            case Every.Year:
                var year = InMonth(day.Year, Month);
                return year > day ? year : InMonth(day.Year + 1, Month);

            default:
                return day.AddDays(1);
        }
    }

    internal DateOnly OnOrAfter(DateOnly day) => NextAfter(day.AddDays(-1));

    /// <summary>The 31st is the last day of a shorter month: rent is due in February too.</summary>
    private DateOnly InMonth(int year, int month) => new(year, month, Math.Min(Day, DateTime.DaysInMonth(year, month)));

    /// <summary>False for what a hand-edited file could say and nothing could be done with.</summary>
    internal bool IsSound => Every switch
    {
        Every.Day => true,
        Every.Week => (On & Weekdays.All) != 0 && (On & ~Weekdays.All) == 0,
        Every.Month => Day is >= 1 and <= 31,
        Every.Year => Month is >= 1 and <= 12 && Day >= 1 && Day <= DateTime.DaysInMonth(2028, Month),
        _ => false,
    };
}
