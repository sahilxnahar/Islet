// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Timers;

/// <summary>Moments and repeats in words.</summary>
internal static class Wording
{
    /// <summary>"09:00", "tomorrow at 09:00", "Friday at 09:00", "31 December at 09:00".</summary>
    internal static string When(DateTime utc, DateTime nowUtc, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
        var today = ReminderTimes.Today(nowUtc, zone);
        var day = DateOnly.FromDateTime(local);
        var time = local.ToString("t", CultureInfo.CurrentCulture);

        return (day.DayNumber - today.DayNumber) switch
        {
            0 => $"today at {time}",
            1 => $"tomorrow at {time}",
            -1 => $"yesterday at {time}",
            > 1 and < 7 => $"{local.ToString("dddd", CultureInfo.CurrentCulture)} at {time}",
            _ => $"{Day(day, today)} at {time}",
        };
    }

    private static string Day(DateOnly day, DateOnly today) =>
        day.ToString(day.Year == today.Year ? "ddd d MMMM" : "ddd d MMMM yyyy", CultureInfo.CurrentCulture);

    /// <summary>The line under the name of something that is due.</summary>
    internal static string Due(DueItem item, DateTime nowUtc, TimeZoneInfo zone)
    {
        var when = When(item.DueUtc, nowUtc, zone);
        var line = item.Late > TimeSpan.Zero
            ? $"Late: {(item.IsReminder ? "this was due" : "it finished")} {when}, {Lengths.Roughly(item.Late)} before Islet could say so."
            : item.IsReminder ? $"Due {when}." : $"Time is up. It finished {when}.";

        return item.Times > 1
            ? string.Create(CultureInfo.CurrentCulture, $"{line} It has come due {(item.Times == 2 ? "twice" : $"{item.Times} times")} without an answer.")
            : line;
    }

    /// <summary>"Every day", "Weekdays", "Monday, Thursday".</summary>
    internal static string Days(IReadOnlyCollection<DayOfWeek> days)
    {
        if (days.Count == 7) return "Every day";
        var weekend = days.Contains(DayOfWeek.Saturday) || days.Contains(DayOfWeek.Sunday);
        if (days.Count == 5 && !weekend) return "Monday to Friday";
        return string.Join(", ", Week().Where(days.Contains).Select(d => CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(d)));
    }

    /// <summary>The week in the order this computer writes it.</summary>
    internal static IEnumerable<DayOfWeek> Week()
    {
        var first = (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        return Enumerable.Range(0, 7).Select(n => (DayOfWeek)((first + n) % 7));
    }

    internal static string Minutes(int minutes) => Lengths.Say(TimeSpan.FromMinutes(minutes));
}
