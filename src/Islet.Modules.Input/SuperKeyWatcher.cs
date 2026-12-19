// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Input;

/// <summary>What the hook should do with the event it just described.</summary>
internal enum SuperKeyOutcome
{
    /// <summary>Nothing to do with the super key. Let it through.</summary>
    Pass = 0,

    /// <summary>Drop it and do nothing else.</summary>
    Swallow = 1,

    /// <summary>
    /// Drop it, then send the Windows key down that was held back, then send this
    /// event again. For the first key of a combination: the shell has to see Win
    /// before it sees E.
    /// </summary>
    ReplayWithSuper = 2,

    /// <summary>
    /// Drop it and send the Windows key down and straight back up, so the shell
    /// gets the plain tap it was always going to get.
    /// </summary>
    HandOverTap = 3,

    /// <summary>Drop it and run Islet's action. The tap was ours.</summary>
    Fire = 4,

    /// <summary>
    /// Send the Windows key down that was held back, and let this event through
    /// unchanged. For a mouse click during the hold, where re-sending the click
    /// would be worse than the small race this leaves.
    /// </summary>
    HandOverAndPass = 5,
}

/// <summary>
/// Makes the Windows key, pressed and released on its own, open something of
/// Islet's — without breaking Win+E, Win+L, Win+Shift+S or any of the rest.
///
/// <para><b>Why the obvious way does not work.</b> Watch for the release and act
/// if nothing was pressed in between: that is the right rule, and acting on it is
/// too late. By the time the release arrives the shell has already had the press,
/// and releasing a Windows key the shell saw go down opens the Start menu. There
/// is no way to take that back and no way to tell the shell, after the fact, that
/// the press was not for it.</para>
///
/// <para><b>So the press is held back instead.</b> The Windows key going down is
/// swallowed and remembered. Nothing has been lost yet, because on its own a held
/// Windows key does nothing in Windows either — every one of its combinations is
/// decided when the <em>other</em> key arrives, and the plain tap is decided on
/// release. Three things can happen next, and each one gives the shell exactly
/// what it would have had:</para>
///
/// <list type="number">
/// <item><b>Another key is pressed.</b> That key is swallowed too, and the pair is
/// sent again in order — Windows down, then the key. Win+E opens Explorer, Win+L
/// locks, Win+Shift+S starts a snip. The cost is that the combination goes out a
/// fraction of a millisecond late, from <see cref="KeyInjector"/>'s thread.</item>
/// <item><b>The Windows key is released quickly, alone.</b> Nobody but this class
/// ever saw it. The Start menu does not open because the shell was never told
/// anything, and Islet's action runs instead.</item>
/// <item><b>The Windows key is held and then released.</b> Over
/// <see cref="TapMs"/> this is not a tap, so the key is handed back: down and up
/// are sent together and the Start menu opens as it always did. This is the escape
/// hatch — hold the key a moment longer and Windows behaves normally — and it is
/// the reason this is safe to leave switched on.</item>
/// </list>
///
/// <para><b>What it still costs.</b> While the key is held back,
/// <c>GetAsyncKeyState(VK_LWIN)</c> reads as up, so a program watching the Windows
/// key directly rather than through its combinations will not see it for those few
/// hundred milliseconds. Nothing in Islet does, and nothing common does, but it is
/// a real difference and not a theoretical one. A mouse click during the hold is
/// the other one: the key is handed back and the click goes through untouched,
/// which leaves a race the width of one queue hop in which Win+click can land as a
/// plain click.</para>
///
/// <para>Nothing is ever dropped. Every path either passes the event or sends it
/// again, and the caller checks that the replacement was queued before it swallows
/// the original — if the queue will not take it, the original goes through and the
/// feature does nothing for that keystroke. A super key that eats keystrokes would
/// be worse than no super key, and this is the line that makes sure it cannot.
/// </para>
///
/// <para>Pure. No hook, no clock, no Win32: the caller describes an event and is
/// told what to do about it, which is what lets every one of these paths be driven
/// to the millisecond by the checks.</para>
/// </summary>
internal sealed class SuperKeyWatcher
{
    /// <summary>
    /// Below this a tap would be hard to perform on purpose. A deliberate tap of a
    /// key is 60 to 120 ms.
    /// </summary>
    internal const int MinTapMs = 120;

    /// <summary>
    /// Above this the escape hatch stops being reachable: somebody who wants the
    /// Start menu should not have to hold the key for a second and a half.
    /// </summary>
    internal const int MaxTapMs = 900;

    /// <summary>
    /// Comfortably longer than a tap, comfortably shorter than the deliberate hold
    /// somebody uses to get the Start menu back.
    /// </summary>
    internal const int DefaultTapMs = 400;

    private enum Phase
    {
        /// <summary>The Windows key is not down, as far as this class is concerned.</summary>
        Idle = 0,

        /// <summary>Its press has been swallowed and not yet accounted for.</summary>
        Held = 1,

        /// <summary>The press has been handed to the shell; everything now passes.</summary>
        HandedOver = 2,
    }

    private Phase _phase;
    private int _superKey;
    private long _downMs;
    private int _tapMs = DefaultTapMs;

    internal int TapMs
    {
        get => _tapMs;
        set => _tapMs = Math.Clamp(value, MinTapMs, MaxTapMs);
    }

    /// <summary>How many lone taps have run Islet's action.</summary>
    internal long FiredCount { get; private set; }

    /// <summary>How many presses were handed back to the shell untouched.</summary>
    internal long HandedOverCount { get; private set; }

    /// <summary>The Windows key the hold belongs to, for the replay.</summary>
    internal ushort HeldKey => (ushort)(_superKey == 0 ? NativeMethods.VkLwin : _superKey);

    /// <summary>True while a press is being held back.</summary>
    internal bool IsHolding => _phase == Phase.Held;

    internal static bool IsSuperKey(int virtualKey) =>
        virtualKey is NativeMethods.VkLwin or NativeMethods.VkRwin;

    internal SuperKeyOutcome KeyDown(int virtualKey, long nowMs)
    {
        if (IsSuperKey(virtualKey))
        {
            switch (_phase)
            {
                case Phase.Idle:
                    _phase = Phase.Held;
                    _superKey = virtualKey;
                    _downMs = nowMs;
                    return SuperKeyOutcome.Swallow;

                case Phase.Held when virtualKey == _superKey:
                    // Windows does not auto-repeat this key, but a remapper or a
                    // keyboard with its own firmware might. Still the same hold.
                    return SuperKeyOutcome.Swallow;

                case Phase.Held:
                    // The other Windows key, with one already held. Two Windows
                    // keys at once is nobody's shortcut; hand the first one back
                    // and stop guessing.
                    _phase = Phase.HandedOver;
                    HandedOverCount++;
                    return SuperKeyOutcome.HandOverAndPass;

                default:
                    return SuperKeyOutcome.Pass;
            }
        }

        if (_phase != Phase.Held) return SuperKeyOutcome.Pass;

        // The first key of a combination. This is the path Win+E takes.
        _phase = Phase.HandedOver;
        HandedOverCount++;
        return SuperKeyOutcome.ReplayWithSuper;
    }

    internal SuperKeyOutcome KeyUp(int virtualKey, long nowMs)
    {
        if (!IsSuperKey(virtualKey))
        {
            // A key released during the hold was pressed before it — somebody was
            // already holding Shift. It is not part of a combination with a key the
            // shell has never seen, so it passes and the hold stands.
            return SuperKeyOutcome.Pass;
        }

        switch (_phase)
        {
            case Phase.Held when virtualKey == _superKey:
                _phase = Phase.Idle;

                if (nowMs - _downMs <= _tapMs)
                {
                    FiredCount++;
                    return SuperKeyOutcome.Fire;
                }

                // Held too long to be a tap. Give the shell the whole press.
                HandedOverCount++;
                return SuperKeyOutcome.HandOverTap;

            case Phase.HandedOver:
                // The shell has the press; this release is what ends it.
                _phase = Phase.Idle;
                return SuperKeyOutcome.Pass;

            default:
                _phase = Phase.Idle;
                return SuperKeyOutcome.Pass;
        }
    }

    /// <summary>
    /// A mouse button went down. Win+click is a real combination — Win and a click
    /// on a task bar button opens a new window — so the press is handed back rather
    /// than held through it.
    /// </summary>
    internal SuperKeyOutcome MouseDown()
    {
        if (_phase != Phase.Held) return SuperKeyOutcome.Pass;

        _phase = Phase.HandedOver;
        HandedOverCount++;
        return SuperKeyOutcome.HandOverAndPass;
    }

    /// <summary>
    /// Forgets the hold without handing anything back. For the hook coming out:
    /// there is nothing to hand back to, since the hook is about to stop existing.
    /// </summary>
    internal void Reset()
    {
        _phase = Phase.Idle;
        _superKey = 0;
        _downMs = 0;
    }

    /// <summary>Zeroes the counters. The checks use it; nothing else should.</summary>
    internal void ResetCounts()
    {
        FiredCount = 0;
        HandedOverCount = 0;
    }
}
