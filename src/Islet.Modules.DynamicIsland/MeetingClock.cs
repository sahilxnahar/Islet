// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Shared;
using System.Globalization;

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// When to say something about the next meeting, and what.
///
/// Twice for each: once ahead, by as long as the person chose, and once for the last
/// minute, which the island counts down. Not a pill that stays up for ten minutes: the
/// island is in the way of whatever is under it, and the first notice has said the time.
/// </summary>
internal sealed class MeetingClock
{
    /// <summary>How long before the start the countdown goes up.</summary>
    internal static readonly TimeSpan Last = TimeSpan.FromMinutes(1);

    private enum Said { Ahead = 1, Countdown = 2 }

    private readonly Dictionary<DateTimeOffset, Said> _said = [];
    private TimeSpan _lead;

    internal MeetingClock(TimeSpan lead) => _lead = lead;

    internal void Use(TimeSpan lead) => _lead = lead;

    /// <summary>
    /// What to say now, or null. While it is <paramref name="quiet"/> nothing is said
    /// and nothing is ticked off, so a film that ends five minutes before a meeting is
    /// followed by being told about it.
    /// </summary>
    internal IslandNotice? Say(IReadOnlyList<Meeting> meetings, DateTimeOffset now, bool quiet, bool use24Hour)
    {
        foreach (var over in _said.Keys.Where(s => s <= now).ToList()) _said.Remove(over);

        if (quiet) return null;

        // Everything that starts together is one notice. Two of them would each replace
        // the other.
        foreach (var together in meetings.Where(m => m.Start > now).GroupBy(m => m.Start).OrderBy(g => g.Key))
        {
            var left = together.Key - now;
            Said stage;

            if (left <= Last) stage = Said.Countdown;
            else if (left <= _lead) stage = Said.Ahead;
            else break;

            if (_said.TryGetValue(together.Key, out var already) && already >= stage) continue;

            _said[together.Key] = stage;
            return Notice([.. together], left, stage == Said.Countdown, use24Hour);
        }

        return null;
    }

    /// <summary>When it is next worth asking. Null if nothing in the list is still to be said.</summary>
    internal DateTimeOffset? Next(IReadOnlyList<Meeting> meetings, DateTimeOffset now)
    {
        DateTimeOffset? next = null;

        foreach (var meeting in meetings)
        {
            foreach (var due in new[] { meeting.Start - _lead, meeting.Start - Last })
            {
                if (due > now && (next is null || due < next)) next = due;
            }
        }

        return next;
    }

    private static IslandNotice Notice(List<Meeting> together, TimeSpan left, bool countdown, bool use24Hour)
    {
        var first = together[0];
        var title = first.Title.Length > 0 ? first.Title : "A calendar event";
        if (together.Count > 1) title += $" (and {(together.Count - 1).ToString(CultureInfo.CurrentCulture)} more)";

        var at = first.Start.ToLocalTime().ToString(use24Hour ? "HH:mm" : "h:mm tt", CultureInfo.CurrentCulture);

        // Segoe's Calendar.
        const string glyph = "\uE787";

        if (countdown) return new IslandNotice(glyph, title, "") { CountsDownTo = first.Start };

        // Rounded, so that "ten minutes before" says ten and not nine for being woken a
        // moment late.
        var minutes = Math.Max(1, (int)Math.Round(left.TotalMinutes));
        var detail = minutes == 1
            ? $"In 1 minute, at {at}"
            : $"In {minutes.ToString(CultureInfo.CurrentCulture)} minutes, at {at}";

        return new IslandNotice(glyph, title, first.Place.Length > 0 ? $"{detail} · {first.Place}" : detail);
    }

    /// <summary>The line under the title while it counts.</summary>
    internal static string CountdownText(TimeSpan left) =>
        "Starts in " + Rounded(left).ToString(@"m\:ss", CultureInfo.InvariantCulture);

    /// <summary>The same in words, for a screen reader.</summary>
    internal static string CountdownWords(TimeSpan left) => "Starts in " + TrackProgress.Words(Rounded(left));

    /// <summary>Up, so that it reaches nought when the meeting starts and not a second before.</summary>
    private static TimeSpan Rounded(TimeSpan left) =>
        TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(left.TotalSeconds)));
}
