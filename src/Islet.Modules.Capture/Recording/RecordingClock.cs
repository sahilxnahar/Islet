// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Capture.Recording;

/// <summary>
/// Where the film is, given the time. Everything is in units of 100 nanoseconds by the
/// performance counter, which is what pictures and sound are both stamped with.
/// </summary>
internal sealed class RecordingClock(long began, int fps)
{
    internal const long Second = 10_000_000;

    private long _skipped;
    private long _pausedAt;

    internal bool IsPaused { get; private set; }

    /// <summary>The number of the next picture to be written.</summary>
    internal long Next { get; private set; }

    /// <summary>Pictures there was no time for.</summary>
    internal long Missed { get; private set; }

    /// <summary>How much film there is at a moment. Stands still during a pause.</summary>
    internal long Film(long now) => (IsPaused ? _pausedAt : now) - began - _skipped;

    internal long TimeOf(long picture) => picture * Second / fps;

    /// <summary>When the next picture is due.</summary>
    internal long Due => began + _skipped + TimeOf(Next);

    /// <summary>
    /// The picture to write now, or null if it is too early. One that comes late is written
    /// where it belongs, and those it should have followed are counted and not made up for:
    /// catching up is what makes a slow computer slower.
    /// </summary>
    internal long? Take(long now)
    {
        if (IsPaused || now < Due) return null;

        var current = Film(now) * fps / Second;
        if (current > Next)
        {
            Missed += current - Next;
            Next = current;
        }

        return Next++;
    }

    internal void Pause(long now)
    {
        if (IsPaused) return;
        IsPaused = true;
        _pausedAt = now;
    }

    internal void Resume(long now)
    {
        if (!IsPaused) return;
        IsPaused = false;
        _skipped += now - _pausedAt;
    }
}
