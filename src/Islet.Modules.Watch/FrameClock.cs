// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Watch;

/// <summary>
/// Decides which arriving frames are worth the copy.
///
/// Windows.Graphics.Capture does not deliver frames on a schedule: it delivers one
/// every time the watched window presents. A window showing a video presents sixty
/// times a second, and a window showing a finished build presents not at all. Every
/// frame that arrives must still be dequeued and disposed or the pool backs up, but
/// only the ones this clock lets through are copied off the GPU and drawn.
///
/// That distinction is the whole cost story for this module. Dropping a frame costs
/// a dequeue and a dispose; keeping one costs a GPU readback, a buffer copy and a
/// WPF repaint. At four frames a second against a sixty-hertz window, fifty-six out
/// of every sixty arrivals cost almost nothing.
///
/// Monotonic tick counts, not wall-clock time: the machine's clock can be set
/// backwards by an hour while a watch is running, and a frame clock that stalls
/// until the hour is up is a frozen island.
/// </summary>
internal sealed class FrameClock
{
    public const int MinimumFps = 1;
    public const int MaximumFps = 30;
    public const int DefaultFps = 4;

    private long _nextDue;
    private int _fps = DefaultFps;

    /// <summary>Frames a second, clamped to something a person would ask for.</summary>
    public int Fps
    {
        get => _fps;
        set
        {
            var wanted = Math.Clamp(value, MinimumFps, MaximumFps);
            if (wanted == _fps) return;

            _fps = wanted;

            // Raising the rate should take effect on the next frame, not after the
            // old, longer interval has finished running down.
            _nextDue = 0;
        }
    }

    /// <summary>The gap between frames at the current rate, in stopwatch ticks.</summary>
    public long IntervalTicks => System.Diagnostics.Stopwatch.Frequency / _fps;

    /// <summary>
    /// Whether a frame arriving at <paramref name="now"/> should be drawn, and if so
    /// books the next slot. Call it exactly once per arriving frame: it is not a
    /// query, it advances.
    /// </summary>
    public bool ShouldRender(long now)
    {
        if (now < _nextDue) return false;

        var interval = IntervalTicks;

        // A watch that has been idle for a minute — a window that presented nothing
        // and then presented once — must not be owed sixty frames. The next slot is
        // measured from now, not from the slot that was missed, so there is never a
        // burst to catch up on. The same arithmetic covers the clock jumping
        // backwards, which would otherwise leave _nextDue unreachably far ahead.
        _nextDue = now + interval;
        return true;
    }

    /// <summary>
    /// Forgets the booking, so the very next frame is drawn. Used when a watch is
    /// attached or reattached: the first frame of a new window should appear at
    /// once rather than up to a second later.
    /// </summary>
    public void Reset() => _nextDue = 0;
}
