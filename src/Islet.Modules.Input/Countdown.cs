// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Input;

/// <summary>
/// The arithmetic behind the countdown, with no clock of its own.
///
/// Every method takes the time rather than reading it, which is the only reason
/// the checks can cover the moment it reaches zero, the moment it goes past zero
/// and the moment the clock jumps — none of which can be waited for.
///
/// Monotonic throughout: these are <see cref="Environment.TickCount64"/> values,
/// not wall-clock times, so changing the time zone or stepping the clock during a
/// lock cannot extend it.
/// </summary>
internal readonly record struct Countdown(long StartMs, int TotalMs)
{
    /// <summary>The shortest lock the settings page offers.</summary>
    internal const int MinimumSeconds = 5;

    /// <summary>
    /// The longest. Five minutes is far more than wiping a screen takes, and the
    /// cap exists so that a mistyped number cannot lock the machine for an hour.
    /// </summary>
    internal const int MaximumSeconds = 300;

    internal const int DefaultSeconds = 30;

    internal static int Clamp(int seconds) => Math.Clamp(seconds, MinimumSeconds, MaximumSeconds);

    /// <summary>A countdown of a whole number of seconds, starting now.</summary>
    internal static Countdown FromSeconds(long startMs, int seconds) =>
        new(startMs, seconds * 1000);

    internal long DeadlineMs => StartMs + TotalMs;

    /// <summary>Milliseconds left, never below zero.</summary>
    internal long RemainingMs(long nowMs) => Math.Max(0, DeadlineMs - nowMs);

    /// <summary>
    /// Seconds left as a person counts them: 30 at the start, 1 for the whole of
    /// the last second, 0 only once it is actually over. That is a ceiling, not a
    /// rounding — a floor would show 0 for a whole second while input was still
    /// locked, which is the one number it must never show early.
    /// </summary>
    internal int RemainingSeconds(long nowMs)
    {
        var remaining = RemainingMs(nowMs);
        return (int)((remaining + 999) / 1000);
    }

    /// <summary>How far through, 0 to 1. Used for the ring on the panel.</summary>
    internal double Fraction(long nowMs)
    {
        if (TotalMs <= 0) return 1;

        var total = (double)TotalMs;
        var elapsed = nowMs - StartMs;
        return Math.Clamp(elapsed / total, 0, 1);
    }

    internal bool IsOver(long nowMs) => nowMs >= DeadlineMs;

    /// <summary>The big number in the middle of the panel.</summary>
    internal string Text(long nowMs) =>
        RemainingSeconds(nowMs).ToString(CultureInfo.CurrentCulture);
}
