// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Usage;

internal static class Wording
{
    internal static string Length(TimeSpan time)
    {
        var minutes = (int)Math.Floor(time.TotalMinutes);
        if (minutes == 0) return time > TimeSpan.Zero ? "under a minute" : "nothing";
        return (minutes / 60, minutes % 60) switch
        {
            (0, var m) => $"{m} min",
            (var h, 0) => $"{h} h",
            var (h, m) => $"{h} h {m} min",
        };
    }

    internal static string Exact(TimeSpan time) =>
        (time.TotalHours >= 1 ? $"{(int)time.TotalHours} h " : "") + (time.TotalMinutes >= 1 ? $"{time.Minutes} min " : "") + $"{time.Seconds} s";

    internal static string Day(DateOnly day, DateOnly today) =>
        day == today ? "Today" : day == today.AddDays(-1) ? "Yesterday" : Date(day, today, "dddd d MMMM");

    internal static string Week(DateOnly first, DateOnly today)
    {
        if (first == FirstOfWeek(today)) return "This week";
        if (first == FirstOfWeek(today).AddDays(-7)) return "Last week";
        return $"{Date(first, today, "d MMMM")} to {Date(first.AddDays(6), today, "d MMMM")}";
    }

    internal static string Date(DateOnly day, DateOnly today, string format) =>
        day.ToString(day.Year == today.Year ? format : format + " yyyy", CultureInfo.CurrentCulture);

    internal static DateOnly FirstOfWeek(DateOnly day) =>
        day.AddDays(-(((int)day.DayOfWeek - (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek + 7) % 7));

    internal static string Days(int days) => days switch
    {
        1 => "1 day",
        365 => "A year",
        _ => $"{days} days",
    };
}
