// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Islet.Modules.Power;

/// <summary>One change of theme, at a moment that is the same whatever the clock on the wall does.</summary>
internal readonly record struct ThemeChange(DateTime AtUtc, bool Dark);

/// <summary>
/// Which theme change came last and which comes next. Only arithmetic: it is given the
/// time and the time zone, and asks Windows nothing.
/// </summary>
internal static class ThemeTimes
{
    /// <summary>Null when both times are the same, which asks for nothing.</summary>
    internal static (ThemeChange Last, ThemeChange Next)? Around(DateTime nowUtc, TimeOnly lightAt, TimeOnly darkAt, TimeZoneInfo zone)
    {
        if (lightAt == darkAt) return null;

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone));

        // Two days each way, so there is always one on either side, even beside a change of
        // the clocks.
        var changes = new List<ThemeChange>();
        for (var day = -2; day <= 2; day++)
        {
            changes.Add(new ThemeChange(ToUtc(today.AddDays(day), lightAt, zone), Dark: false));
            changes.Add(new ThemeChange(ToUtc(today.AddDays(day), darkAt, zone), Dark: true));
        }

        changes.Sort((a, b) => a.AtUtc.CompareTo(b.AtUtc));
        return (changes.Last(c => c.AtUtc <= nowUtc), changes.First(c => c.AtUtc > nowUtc));
    }

    private static DateTime ToUtc(DateOnly day, TimeOnly time, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(time, DateTimeKind.Unspecified);

        // The night the clocks go forward some times never happen. Half past two becomes
        // half past three, which is when it would have been.
        if (zone.IsInvalidTime(local)) return Utc(local - zone.GetUtcOffset(local.AddHours(-3)));

        // The night they go back some times happen twice. The first one counts, and the
        // second is not a second change.
        if (zone.IsAmbiguousTime(local)) return Utc(local - zone.GetAmbiguousTimeOffsets(local).Max());

        return Utc(local - zone.GetUtcOffset(local));

        static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
    }
}
