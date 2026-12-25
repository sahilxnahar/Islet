// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Planner;

/// <summary>Days, times and repeats in words. Whole sentences, so that each can be translated.</summary>
internal static class Wording
{
    /// <summary>The words follow the language Islet is in; the shape of a time follows Windows.</summary>
    private static CultureInfo Culture => LanguageChoice.Culture;

    internal static string DayName(DayOfWeek day) => Culture.DateTimeFormat.GetDayName(day);

    internal static string Time(TimeOnly time) => time.ToString("t", CultureInfo.CurrentCulture);

    /// <summary>"31 December", with the year if it is another one.</summary>
    internal static string Date(DateOnly day, DateOnly today) =>
        day.ToString(day.Year == today.Year ? "d MMMM" : "d MMMM yyyy", Culture);

    /// <summary>"Today", "Tomorrow", "Friday 1 January".</summary>
    internal static string Day(DateOnly day, DateOnly today) => (day.DayNumber - today.DayNumber) switch
    {
        0 => Tr("Today"),
        1 => Tr("Tomorrow"),
        -1 => Tr("Yesterday"),
        _ => $"{DayName(day.DayOfWeek)} {Date(day, today)}",
    };

    internal static string When(DateOnly day, TimeOnly? time, DateOnly today)
    {
        if (time is not { } at) return Day(day, today);

        var clock = Time(at);
        return (day.DayNumber - today.DayNumber) switch
        {
            0 => Tr($"Today at {clock}"),
            1 => Tr($"Tomorrow at {clock}"),
            -1 => Tr($"Yesterday at {clock}", "next to tomorrow, which some languages have the same word for"),
            _ => Tr($"{Day(day, today)} at {clock}"),
        };
    }

    internal static string Repeats(Repeat repeat, DateOnly today)
    {
        switch (repeat.Every)
        {
            case Every.Day: return Tr("every day");
            case Every.Week when repeat.On == Weekdays.All: return Tr("every day");
            case Every.Week when repeat.On == Weekdays.Workdays: return Tr("Monday to Friday");
            case Every.Week:
                var days = string.Join(", ", Week().Where(d => repeat.On.HasFlag(Repeat.Flag(d))).Select(DayName));
                return Tr($"every {days}");
            case Every.Month:
                return repeat.Day > 28 ? Tr($"every month on day {repeat.Day}, or the last day of a shorter one") : Tr($"every month on day {repeat.Day}");
            default:
                // A leap year, so that the 29th of February has a date to be written as.
                var date = Date(new DateOnly(2028, repeat.Month, repeat.Day), new DateOnly(2028, 1, 1));
                return Tr($"every year on {date}");
        }
    }

    /// <summary>The week in the order this computer writes it.</summary>
    internal static IEnumerable<DayOfWeek> Week()
    {
        var first = (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        return Enumerable.Range(0, 7).Select(n => (DayOfWeek)((first + n) % 7));
    }

    /// <summary>What a sentence was taken to mean, apart from what there is to do.</summary>
    internal static string Understood(Reading reading, DateOnly today) => Under(reading.Day, reading.Time, reading.Repeat, today) ?? Tr("No day, just on the list");

    /// <summary>The line under a to-do. Null for one with no day.</summary>
    internal static string? Under(DateOnly? day, TimeOnly? time, Repeat? repeat, DateOnly today)
    {
        if (day is not { } on) return null;
        var when = When(on, time, today);
        if (repeat is null) return when;

        var again = Repeats(repeat, today);
        return Tr($"{when}, then {again}");
    }

    /// <summary>The line under something that is due.</summary>
    internal static string Due(DueTodo due, DateOnly today)
    {
        // In the middle of a sentence, where "Today" has no capital in English.
        var when = Said(due.Day, due.Time, today);
        var line = due.IsLate ? Tr($"Late: this was due {when}.") : due.Time is null ? Tr("Due today.") : Tr($"Due {when}.");
        if (due.Missed == 0) return line;

        var times = due.Missed + 1;
        return line + " " + Plural(times, $"It has come round {times} time without being ticked off.", $"It has come round {times} times without being ticked off.");
    }

    private static string Said(DateOnly day, TimeOnly? time, DateOnly today)
    {
        var ago = today.DayNumber - day.DayNumber;
        if (time is not { } at) return ago switch { 0 => Tr("today", "middle of a sentence"), 1 => Tr("yesterday"), _ => Tr($"on {Day(day, today)}") };

        var clock = Time(at);
        return ago switch
        {
            0 => Tr($"today at {clock}"),
            1 => Tr($"yesterday at {clock}"),
            _ => Tr($"on {Day(day, today)} at {clock}"),
        };
    }
}
