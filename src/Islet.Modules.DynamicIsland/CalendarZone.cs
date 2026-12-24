// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// Turns a time written in a calendar file into a moment.
///
/// Windows' own zone data is used wherever the name can be matched to it. Failing
/// that, the file's own VTIMEZONE block is, because a calendar exported from a server
/// can name a zone anything it likes and describe it underneath.
///
/// An hour that a clock change skips, or runs through twice, is read the way RFC 5545
/// says: as if the change had not happened yet.
/// </summary>
internal abstract class CalendarZone
{
    internal static CalendarZone Utc { get; } = new FromWindows(TimeZoneInfo.Utc);

    /// <summary>For a time with no zone, which means that time wherever the person is.</summary>
    internal static CalendarZone Here => new FromWindows(TimeZoneInfo.Local);

    internal abstract DateTimeOffset At(DateTime wallClock);

    /// <summary>
    /// A zone by name, or null. Takes Windows names, IANA names, the long names Outlook
    /// writes, and an IANA name with a program's own prefix in front of it.
    /// </summary>
    internal static CalendarZone? Named(string id)
    {
        id = id.Trim().Trim('"');
        if (id.Length == 0) return null;
        if (id.Equals("UTC", StringComparison.OrdinalIgnoreCase) ||
            id.Equals("GMT", StringComparison.OrdinalIgnoreCase)) return Utc;

        if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone)) return new FromWindows(zone);

        // "/mozilla.org/20050126_1/America/New_York", and three parts for the likes of
        // America/Argentina/Buenos_Aires.
        var parts = id.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var take = Math.Min(3, parts.Length - 1); take >= 2; take--)
        {
            if (TimeZoneInfo.TryFindSystemTimeZoneById(string.Join('/', parts[^take..]), out zone))
                return new FromWindows(zone);
        }

        // "(UTC-05:00) Eastern Time (US & Canada)".
        foreach (var candidate in TimeZoneInfo.GetSystemTimeZones())
        {
            if (string.Equals(candidate.DisplayName, id, StringComparison.OrdinalIgnoreCase))
                return new FromWindows(candidate);
        }

        return null;
    }

    private sealed class FromWindows(TimeZoneInfo zone) : CalendarZone
    {
        internal override DateTimeOffset At(DateTime wallClock)
        {
            var time = DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified);

            // For a skipped hour GetUtcOffset already gives the offset from before the
            // change. For a repeated one it gives the second; the first is the larger.
            var offset = zone.IsAmbiguousTime(time)
                ? zone.GetAmbiguousTimeOffsets(time).Max()
                : zone.GetUtcOffset(time);

            return new DateTimeOffset(time, offset);
        }
    }
}

/// <summary>One STANDARD or DAYLIGHT block: when it starts, and the offset either side.</summary>
internal sealed record ZoneChange(DateTime Start, TimeSpan From, TimeSpan To, RecurrenceRule? Rule);

/// <summary>A zone as a calendar file describes it, for names Windows does not have.</summary>
internal sealed class DescribedZone : CalendarZone
{
    private readonly List<(DateTime When, TimeSpan From, TimeSpan To)> _changes = [];

    /// <param name="changes">At least one.</param>
    /// <param name="last">How far ahead to work the changes out.</param>
    internal DescribedZone(IEnumerable<ZoneChange> changes, DateTime last)
    {
        // All of them once, rather than again for every event: Outlook starts its rules
        // in 1601, so each is some four hundred dates long.
        foreach (var change in changes)
        {
            if (change.Rule is null)
            {
                _changes.Add((change.Start, change.From, change.To));
                continue;
            }

            foreach (var when in change.Rule.From(change.Start, last))
            {
                // UNTIL is in UTC here by rule, and the offset to read it with is the
                // one being changed from.
                var moment = change.Rule.UntilIsUtc ? when - change.From : when;
                if (moment > change.Rule.Until) break;

                _changes.Add((when, change.From, change.To));
            }
        }

        _changes.Sort((a, b) => a.When.CompareTo(b.When));
    }

    internal override DateTimeOffset At(DateTime wallClock)
    {
        var time = DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified);

        var index = _changes.FindLastIndex(c => c.When <= time);
        if (index < 0) return new DateTimeOffset(time, _changes[0].From);

        var (when, from, to) = _changes[index];

        // Inside the hour a change forwards skips: the change has not happened yet.
        return new DateTimeOffset(time, to > from && time < when + (to - from) ? from : to);
    }
}
