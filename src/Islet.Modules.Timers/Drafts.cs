// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Timers;

/// <summary>
/// What has been typed so far, and what Islet makes of it. The line under the form is this,
/// so that a misread time is seen before the reminder is added and not when it fails to come.
/// </summary>
/// <param name="Reminder">Null until it can be added.</param>
/// <param name="IsWrong">True when something typed cannot be used, false when something is only missing.</param>
internal readonly record struct ReminderDraft(Reminder? Reminder, string Says, bool IsWrong)
{
    internal static ReminderDraft Read(string text, string time, string day, IReadOnlyCollection<DayOfWeek> days, IClock clock)
    {
        if (string.IsNullOrWhiteSpace(time)) return new(null, "Type a time, such as 9:30, 21:30 or 5pm.", false);
        if (Typed.Time(time) is not { } at) return new(null, "Islet does not understand that time. Try 9:30, 21:30 or 5pm.", true);

        var now = clock.UtcNow;
        var today = ReminderTimes.Today(now, clock.Zone);
        var passed = ReminderTimes.PassedThrough(at, now, clock.Zone);
        var reminder = new Reminder { Text = text.Trim(), Time = at };

        if (days.Count > 0)
        {
            reminder.Days = [.. days.Order()];
            reminder.HandledThrough = passed;
            return new(reminder, $"{Wording.Days(days)}, starting {When(ReminderTimes.Next(reminder, now, clock.Zone)!.Value)}.", false);
        }

        // No day typed: the next time the clock says that.
        DateOnly? date = string.IsNullOrWhiteSpace(day) ? passed.AddDays(1) : Typed.Date(day, today, CultureInfo.CurrentCulture);
        if (date is null) return new(null, "Islet does not understand that day. Try tomorrow, Friday or 31 December.", true);

        reminder.Date = date;
        var due = ReminderTimes.ToUtc(date.Value, at, clock.Zone);
        return due <= now
            ? new(null, $"That has already gone by: {When(due)}.", true)
            : new(reminder, $"Once, {When(due)}, which is in {Lengths.Roughly(due - now)}.", false);

        string When(DateTime utc) => Wording.When(utc, now, clock.Zone);
    }
}
