// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Input;

/// <summary>
/// The way out of a locked keyboard: Esc, three times, inside three seconds, with
/// nothing else touched in between.
///
/// The shape of this is chosen against the thing it has to survive, which is a
/// cloth. A chord — Ctrl+Alt+Shift+something — is the obvious answer and the wrong
/// one, because a cloth dragged over a keyboard holds down a dozen keys at once
/// and satisfies a chord easily. A repeated single key with a reset on anything
/// else is the opposite: a cloth presses neighbours, and every neighbour puts the
/// count back to nothing.
///
/// Note what is deliberately absent: there is no modifier state to get stuck, no
/// dependence on key-up events arriving (a cloth lifting off can drop them), and
/// no timer. It is driven entirely by the key-down events the hook already has.
///
/// Held separate from the hook so it can be driven key by key in the checks.
/// </summary>
internal sealed class EscapeSequence
{
    /// <summary>How many presses. Shown on screen, so changing it changes the panel.</summary>
    internal const int RequiredPresses = 3;

    /// <summary>How long the run may take from the first press to the last.</summary>
    internal const int WindowMs = 3000;

    private int _count;
    private long _firstMs;

    /// <summary>How many presses are in so far, for the panel to draw.</summary>
    internal int Progress => _count;

    /// <summary>
    /// Feeds one key-down. Returns true on the press that completes the sequence.
    /// Key-up events are not passed in and are not needed.
    /// </summary>
    internal bool KeyDown(int virtualKey, long nowMs)
    {
        if (virtualKey != NativeMethods.VkEscape)
        {
            // Anything else at all, including a modifier, starts again.
            _count = 0;
            _firstMs = 0;
            return false;
        }

        // A run that has gone stale starts again from this press rather than being
        // thrown away, so three slow presses followed by three quick ones works.
        if (_count > 0 && nowMs - _firstMs > WindowMs)
        {
            _count = 0;
            _firstMs = 0;
        }

        if (_count == 0) _firstMs = nowMs;
        _count++;

        if (_count < RequiredPresses) return false;

        _count = 0;
        _firstMs = 0;
        return true;
    }

    internal void Reset()
    {
        _count = 0;
        _firstMs = 0;
    }

    /// <summary>What the panel says. One place, so the screen cannot drift from the code.</summary>
    internal static string Instruction =>
        $"Press Esc {RequiredPresses} times to stop now";
}
