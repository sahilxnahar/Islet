// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using Islet.Core;

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// How far through the track, as two times and a fraction, ready to put on screen.
/// </summary>
/// <param name="Elapsed">Time into the track, never negative, never past the end.</param>
/// <param name="Remaining">Time left, or <see cref="TimeSpan.Zero"/> with no length.</param>
/// <param name="Fraction">0 to 1, or 0 with no length.</param>
/// <param name="HasLength">
/// False for a live stream, where the player publishes a position and no end. The
/// elapsed time is still real; the bar and the remaining time are not.
/// </param>
internal readonly record struct TrackProgress(
    TimeSpan Elapsed,
    TimeSpan Remaining,
    double Fraction,
    bool HasLength)
{
    /// <summary>The left-hand figure: <c>1:23</c>, or <c>1:02:03</c> past an hour.</summary>
    internal string ElapsedText => Clock(Elapsed);

    /// <summary>
    /// The right-hand figure: <c>−2:14</c>. Empty when there is no length.
    ///
    /// A minus sign (U+2212), not a hyphen: at this size a hyphen beside a digit
    /// looks like dirt on the screen. The spoken form does not carry it at all.
    /// </summary>
    internal string RemainingText => HasLength ? "\u2212" + Clock(Remaining) : "";

    /// <summary>
    /// The same two figures in words, for the one place that has to say them out
    /// loud. "1:23" is read by a screen reader as a time of day.
    /// </summary>
    internal string Spoken => HasLength
        ? $"{Words(Elapsed)} in, {Words(Remaining)} left"
        : $"{Words(Elapsed)} in";

    private static string Clock(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;

        return span.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalMinutes}:{span.Seconds:00}");
    }

    /// <summary>
    /// A span in words a screen reader can say: "2 minutes 14 seconds".
    /// </summary>
    internal static string Words(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;

        var parts = new List<string>(3);
        var hours = (int)span.TotalHours;

        if (hours > 0) parts.Add(Plural(hours, "hour"));
        if (span.Minutes > 0) parts.Add(Plural(span.Minutes, "minute"));

        // Seconds are dropped once there is an hour on the front: "1 hour 4 minutes
        // 12 seconds left" is longer to hear than the gap it is spoken in.
        if (hours == 0 && (span.Seconds > 0 || parts.Count == 0)) parts.Add(Plural(span.Seconds, "second"));

        return string.Join(" ", parts);
    }

    private static string Plural(int n, string unit) =>
        string.Create(CultureInfo.CurrentCulture, $"{n} {unit}{(n == 1 ? "" : "s")}");
}

/// <summary>
/// Turns what Windows says about the timeline into what the island shows.
///
/// This exists as a function over values, with the clock passed in, because every
/// interesting case here is a case the machine will not produce on demand: a player
/// that published its position four minutes ago and has not spoken since, a track
/// whose position is past its own end, a live stream with no end at all, a position
/// stamped in the future by a machine whose clock moved. None of those can be
/// arranged by playing music and looking at the island.
///
/// <para>
/// The extrapolation is the whole point. A player does not publish a ticking
/// position — <c>GlobalSystemMediaTransportControlsSessionTimelineProperties</c>
/// carries a <c>Position</c> and the <c>LastUpdatedTime</c> at which it was true,
/// and players differ by orders of magnitude in how often they refresh it. Reading
/// <c>Position</c> straight onto the screen gives a counter that freezes for seconds
/// at a time and then jumps. Adding the time since the stamp gives a second hand.
/// </para>
/// </summary>
internal static class TrackClock
{
    /// <summary>
    /// How far past the last stamp the position is still believed while playing.
    ///
    /// Beyond this the player has almost certainly stopped telling the truth —
    /// it has been killed, or it stopped publishing without saying it had paused —
    /// and a counter that has run on alone for ten minutes is worse than no counter.
    /// Within a track with a known length the clamp to the end does this job first;
    /// this is the backstop for a stream, which has no end to clamp to.
    /// </summary>
    private static readonly TimeSpan LongestDrift = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The progress to show, or null when there is nothing honest to say.
    /// </summary>
    /// <param name="time">Exactly what Windows returned.</param>
    /// <param name="playing">
    /// Whether the player is playing. A paused track's position does not move, so
    /// nothing is added to it — a paused counter that keeps counting is a lie that
    /// anyone watching will catch within a second.
    /// </param>
    /// <param name="now">The clock, passed in so the awkward cases can be checked.</param>
    internal static TrackProgress? Read(TrackTime time, bool playing, DateTimeOffset now)
    {
        var length = time.End - time.Start;
        var position = time.Position - time.Start;

        // Nothing published at all. Most players that do not support seeking report
        // the lot as zero rather than leaving the properties out, so this is the
        // common case, not an error.
        if (length <= TimeSpan.Zero && position <= TimeSpan.Zero) return null;

        if (position < TimeSpan.Zero) position = TimeSpan.Zero;

        var elapsed = position + Drift(time.UpdatedAt, playing, now);

        var hasLength = length > TimeSpan.Zero;
        if (hasLength && elapsed > length) elapsed = length;
        if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;

        return new TrackProgress(
            elapsed,
            hasLength ? length - elapsed : TimeSpan.Zero,
            hasLength ? elapsed / length : 0,
            hasLength);
    }

    private static TimeSpan Drift(DateTimeOffset updatedAt, bool playing, DateTimeOffset now)
    {
        if (!playing) return TimeSpan.Zero;

        // A player that never stamped the timeline. Nothing can be inferred from a
        // zero here: it is the default value, not a moment in 1601.
        if (updatedAt == default) return TimeSpan.Zero;

        var drift = now - updatedAt;

        // A stamp in the future. Daylight saving, a time-server correction, or a
        // player with its own idea of the clock. Standing still beats going
        // backwards.
        if (drift < TimeSpan.Zero) return TimeSpan.Zero;

        return drift > LongestDrift ? LongestDrift : drift;
    }
}
