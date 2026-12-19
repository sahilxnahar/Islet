// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Input;

/// <summary>
/// The same fault as <see cref="ClickFilter"/>, on a keyboard: a failing key
/// contact that reports twice, so "the" comes out "thhe".
///
/// <para>The rule is the same — a press less than <see cref="ThresholdMs"/> after
/// the previous release of the same key is the contact bouncing, not a finger —
/// but a keyboard needs two things a mouse does not.</para>
///
/// <list type="number">
/// <item><b>Auto-repeat must survive.</b> Holding a key down produces a stream of
/// presses with no releases between them. Those are not bounces and dropping them
/// would break holding Backspace, which is the single most common thing anybody
/// holds a key down for. So a press while the key is already held is always let
/// through, however fast it arrives.</item>
/// <item><b>Every key keeps its own memory.</b> Bounce is one worn contact, not a
/// worn keyboard: typing "th" quickly must not look like a bouncing T. State is
/// per virtual key, so the window only ever applies to a key against itself.</item>
/// </list>
///
/// <para>As with the click filter, the release belonging to a dropped press is
/// dropped as well — a key-up with no key-down leaves an application believing a
/// modifier is still held, which is a far nastier failure than the one being
/// fixed — and the release of a bounce does not restart the window, because a
/// bounce is not a release.</para>
///
/// <para>Pure. The caller supplies the clock.</para>
/// </summary>
internal sealed class KeyDebounce
{
    internal const int MinThresholdMs = 1;

    /// <summary>
    /// Above this it is eating typing. A fast typist is around 150 ms between
    /// keystrokes and can be a good deal quicker on a rolled pair, so the cap is
    /// set below where a filter could start competing with a hand.
    /// </summary>
    internal const int MaxThresholdMs = 100;

    /// <summary>
    /// Clear of mechanical contact bounce, which is a handful of milliseconds on a
    /// sound switch and up to twenty on a tired one.
    /// </summary>
    internal const int DefaultThresholdMs = 20;

    /// <summary>Virtual-key codes run 0 to 254.</summary>
    private const int KeyCount = 256;

    private struct KeyState
    {
        public long LastUpMs;
        public bool EverUp;
        public bool Suppressing;
        public bool Down;
    }

    private readonly KeyState[] _state = new KeyState[KeyCount];
    private int _thresholdMs = DefaultThresholdMs;

    internal int ThresholdMs
    {
        get => _thresholdMs;
        set => _thresholdMs = Math.Clamp(value, MinThresholdMs, MaxThresholdMs);
    }

    /// <summary>Keystrokes thrown away. Presses, not events.</summary>
    internal long SuppressedCount { get; private set; }

    internal long LastSuppressedMs { get; private set; }

    /// <summary>The key it last dropped, so the page can name it rather than count it.</summary>
    internal int LastSuppressedKey { get; private set; }

    /// <summary>True when this key event should reach the rest of Windows.</summary>
    internal bool Allow(int virtualKey, bool down, long nowMs)
    {
        // A virtual key outside the table is nothing this filter knows how to
        // reason about, and a filter that cannot reason lets things through.
        if ((uint)virtualKey >= KeyCount) return true;

        ref var state = ref _state[virtualKey];

        if (down)
        {
            // Auto-repeat. The key is held; this is Windows repeating it.
            if (state.Down) return true;

            if (state.Suppressing) return false;

            if (state.EverUp && nowMs - state.LastUpMs < _thresholdMs)
            {
                state.Suppressing = true;
                SuppressedCount++;
                LastSuppressedMs = nowMs;
                LastSuppressedKey = virtualKey;
                return false;
            }

            state.Down = true;
            return true;
        }

        if (state.Suppressing)
        {
            state.Suppressing = false;
            return false;
        }

        state.Down = false;
        state.LastUpMs = nowMs;
        state.EverUp = true;
        return true;
    }

    internal void Reset()
    {
        Array.Clear(_state);
        SuppressedCount = 0;
        LastSuppressedMs = 0;
        LastSuppressedKey = 0;
    }
}
