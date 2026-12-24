// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Timers;

/// <summary>
/// When a reminder comes due. Only arithmetic: it is given the time and the time zone and
/// asks Windows nothing.
///
/// A reminder is a time on the clock, not a moment. Nine o'clock is nine o'clock wherever the
/// laptop is, and stays nine o'clock when the clocks change.
/// </summary>
internal static class ReminderTimes
{
    /// <summary>
    /// How far back to look for missed ones. After a year in a drawer, one late reminder is
    /// as good as four hundred.
    /// </summary>
    private const int LooksBackDays = 366;

    internal readonly record struct Missed(DateTime LastUtc, DateOnly LastDay, int Times);

    /// <summary>The ones that have come due and have not been dealt with, or null.</summary>
    internal static Missed? Due(Reminder reminder, DateTime nowUtc, TimeZoneInfo zone)
    {
        var today = Today(nowUtc, zone);

        if (!reminder.Repeats)
        {
            if (reminder.Date is not { } date || date <= reminder.HandledThrough) return null;
            var at = ToUtc(date, reminder.Time, zone);
            return at <= nowUtc ? new Missed(at, date, 1) : null;
        }

        var day = reminder.HandledThrough.AddDays(1);
        if (day < today.AddDays(-LooksBackDays)) day = today.AddDays(-LooksBackDays);

        Missed? found = null;
        for (; day <= today; day = day.AddDays(1))
        {
            if (!reminder.Days.Contains(day.DayOfWeek)) continue;
            var at = ToUtc(day, reminder.Time, zone);
            if (at <= nowUtc) found = new Missed(at, day, (found?.Times ?? 0) + 1);
        }

        return found;
    }

    /// <summary>The next time that is still to come, or null when there is none.</summary>
    internal static DateTime? Next(Reminder reminder, DateTime nowUtc, TimeZoneInfo zone)
    {
        if (!reminder.On) return null;

        if (!reminder.Repeats)
        {
            if (reminder.Date is not { } date || date <= reminder.HandledThrough) return null;
            var at = ToUtc(date, reminder.Time, zone);
            return at > nowUtc ? at : null;
        }

        // Nine days: the same day next week, and one more for a day handled already.
        var today = Today(nowUtc, zone);
        for (var ahead = 0; ahead <= 8; ahead++)
        {
            var day = today.AddDays(ahead);
            if (day <= reminder.HandledThrough || !reminder.Days.Contains(day.DayOfWeek)) continue;
            var at = ToUtc(day, reminder.Time, zone);
            if (at > nowUtc) return at;
        }

        return null;
    }

    /// <summary>The last day whose time has gone by, for a reminder that starts counting from now.</summary>
    internal static DateOnly PassedThrough(TimeOnly time, DateTime nowUtc, TimeZoneInfo zone)
    {
        var today = Today(nowUtc, zone);
        return ToUtc(today, time, zone) <= nowUtc ? today : today.AddDays(-1);
    }

    internal static DateOnly Today(DateTime nowUtc, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone));

    internal static DateTime ToUtc(DateOnly day, TimeOnly time, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(time, DateTimeKind.Unspecified);

        // The night the clocks go forward some times never happen. Half past two becomes
        // half past three, which is when it would have been.
        if (zone.IsInvalidTime(local)) return Utc(local - zone.GetUtcOffset(local.AddHours(-3)));

        // The night they go back some times happen twice. The first one counts.
        if (zone.IsAmbiguousTime(local)) return Utc(local - zone.GetAmbiguousTimeOffsets(local).Max());

        return Utc(local - zone.GetUtcOffset(local));

        static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
    }
}
