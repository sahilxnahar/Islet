// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Input;

/// <summary>The five buttons a low-level mouse hook can tell apart.</summary>
internal enum MouseButton
{
    Left = 0,
    Right = 1,
    Middle = 2,
    X1 = 3,
    X2 = 4,
}

/// <summary>
/// Throws away the second click of a worn microswitch.
///
/// <para>A mouse button is two pieces of sprung metal. As the spring tires they
/// bounce apart and back together on release, and the mouse reports that bounce as
/// a second press. The symptom is unmistakable once you know it: files open when
/// you meant to select them, a drag drops a word twice, a game fires twice per
/// pull. It is a hardware fault and the mouse is otherwise fine, which is why
/// people filter it rather than throw the mouse away.</para>
///
/// <para><b>The rule.</b> A press that arrives less than <see cref="ThresholdMs"/>
/// after the previous release of the <em>same</em> button did not come from a
/// finger. Nobody can press, release and press again in ten milliseconds; the
/// fastest measured human double-click is an order of magnitude slower. So the
/// press is dropped, and so is the release that follows it, because a release with
/// no matching press leaves applications holding a button down that nobody is
/// pressing.</para>
///
/// <para><b>Why the threshold has to be settable, and why it is capped.</b> Switch
/// bounce is a property of one worn switch: some chatter for three milliseconds,
/// some for forty. Too low and the fault gets through; too high and real clicks
/// disappear, which is indistinguishable from a broken mouse. The cap is
/// <see cref="MaxThresholdMs"/>, which is already far above any bounce and well
/// below a deliberate double-click — and whatever is set,
/// <see cref="SuppressedCount"/> says how many clicks this has eaten, so a mistake
/// is visible on the settings page rather than a mystery.</para>
///
/// <para>Pure, and deliberately so: no clock, no hook, no Win32. The caller hands
/// it the time, which is what lets the checks drive a bouncing switch through it
/// to the millisecond on a machine with no mouse.</para>
/// </summary>
internal sealed class ClickFilter
{
    internal const int MinThresholdMs = 1;

    /// <summary>
    /// Above this, a filter is eating clicks rather than chatter. Chosen against
    /// the double-click time Windows ships with (500 ms) rather than against any
    /// measurement of bounce: a filter that can swallow a quarter of a second of
    /// clicking would be a worse fault than the one it fixes.
    /// </summary>
    internal const int MaxThresholdMs = 200;

    /// <summary>
    /// Clear of every bounce measured on the switches people complain about, and
    /// about a sixth of the fastest deliberate double-click.
    /// </summary>
    internal const int DefaultThresholdMs = 25;

    private struct ButtonState
    {
        public long LastUpMs;
        public bool EverUp;
        public bool Suppressing;
        public bool Down;
    }

    private readonly ButtonState[] _state = new ButtonState[5];
    private int _thresholdMs = DefaultThresholdMs;

    /// <summary>
    /// How close two presses have to be to call the second one a fault. Clamped on
    /// the way in: a hand-edited settings file must not be able to switch somebody's
    /// mouse off.
    /// </summary>
    internal int ThresholdMs
    {
        get => _thresholdMs;
        set => _thresholdMs = Math.Clamp(value, MinThresholdMs, MaxThresholdMs);
    }

    /// <summary>
    /// Clicks thrown away. Counts presses, not events — the release that goes with
    /// a dropped press is part of the same click and is not counted twice.
    /// </summary>
    internal long SuppressedCount { get; private set; }

    /// <summary>When the last one was dropped, for the settings page's last line.</summary>
    internal long LastSuppressedMs { get; private set; }

    /// <summary>
    /// True when this event should reach the rest of Windows. The caller passes the
    /// physical state of the button, not its own idea of it, and this object owns
    /// the memory.
    /// </summary>
    internal bool Allow(MouseButton button, bool down, long nowMs)
    {
        ref var state = ref _state[(int)button];

        if (down)
        {
            // An auto-repeat does not exist for a mouse button, so a second press
            // with no release between is the driver resending rather than a bounce;
            // whatever it is, dropping it would strand the button down.
            if (state.Down) return true;

            // Still inside a bounce we already decided about. The physical switch
            // is closed, so the hardware may well send more of these.
            if (state.Suppressing) return false;

            if (state.EverUp && nowMs - state.LastUpMs < _thresholdMs)
            {
                state.Suppressing = true;
                SuppressedCount++;
                LastSuppressedMs = nowMs;
                return false;
            }

            state.Down = true;
            return true;
        }

        if (state.Suppressing)
        {
            // The release belonging to a press nobody outside this object ever saw.
            // The timestamp is deliberately not recorded: a bounce is not a release,
            // and treating it as one would restart the window and swallow the next
            // genuine click as well.
            state.Suppressing = false;
            return false;
        }

        state.Down = false;
        state.LastUpMs = nowMs;
        state.EverUp = true;
        return true;
    }

    /// <summary>Forgets every button. Used when the feature is switched on or off.</summary>
    internal void Reset()
    {
        Array.Clear(_state);
        SuppressedCount = 0;
        LastSuppressedMs = 0;
    }
}
