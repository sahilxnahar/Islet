// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;

namespace Islet.Modules.Desk;

/// <summary>What the pointer and the keyboard are doing at one instant.</summary>
/// <param name="Now">Milliseconds on any clock that only goes forward.</param>
/// <param name="ButtonDown">Any mouse button at all.</param>
/// <param name="FullScreen">A full-screen program or a game is in front.</param>
internal readonly record struct PointerState(long Now, int X, int Y, bool ButtonDown, CornerKey Held, bool FullScreen);

/// <summary>What to do next. A null <paramref name="LookAgainIn"/> means stop looking.</summary>
internal readonly record struct CornerStep(CornerAction Run, int? LookAgainIn);

/// <summary>
/// Turns a push into a corner into an action, or into nothing. Plain data in and plain
/// data out: it reads no pointer, no clock and no screen of its own.
///
/// It is asked to look only from the moment the pointer arrives until the moment it
/// leaves. The rest of the time there is nothing to ask about and nothing running.
///
/// Once it has acted, or decided not to, it does nothing more until the pointer has
/// left. A pointer parked in a corner locks the machine once, not every half second.
/// </summary>
internal sealed class CornerTracker
{
    /// <summary>How often to look while a dwell is being timed.</summary>
    internal const int DwellingEvery = 30;

    /// <summary>
    /// How often to look while waiting for the pointer to leave, and how often once it has
    /// plainly been left there: a corner is where people park a pointer to get it out of
    /// the way of a film.
    /// </summary>
    internal const int LeavingEvery = 250;
    internal const int ParkedEvery = 1000;
    internal const int ParkedAfter = 5000;

    /// <summary>How long somebody has after arriving to press the key as well.</summary>
    internal const int KeyWithin = 2000;

    /// <summary>
    /// A drag that ends in a corner has this long to say so. The mouse belongs to the
    /// program doing the dragging, so a corner first hears of the pointer at the instant
    /// the button comes up, when nothing is held any more. Without this, snapping a window
    /// into the corner of the screen would also lock it.
    /// </summary>
    internal const int DragGrace = 250;

    private CornerPoint _at;
    private CornerSetting _setting = new();
    private bool _active;
    private bool _spent;
    private long _arrived;
    private long _since;
    private long _dragEnded = long.MinValue / 2;
    private int _lastX;
    private int _lastY;

    /// <summary>True from the pointer arriving to the pointer leaving.</summary>
    internal bool IsActive => _active;

    internal CornerPoint At => _at;

    /// <summary>The corners have been rebuilt; whatever was being timed no longer exists.</summary>
    internal void Forget() => _active = false;

    /// <summary>The pointer has just reached a corner.</summary>
    internal CornerStep Arrive(CornerPoint at, CornerSetting setting, PointerState pointer)
    {
        _at = at;
        _setting = setting;
        _active = true;
        _arrived = _since = pointer.Now;
        (_lastX, _lastY) = (pointer.X, pointer.Y);

        _spent = setting.Action == CornerAction.Nothing ||
                 pointer.ButtonDown ||
                 pointer.FullScreen ||
                 pointer.Now - _dragEnded <= DragGrace;

        return Look(pointer);
    }

    /// <summary>
    /// A drag finished somewhere. Told before the corner hears of the pointer or just
    /// after, because Windows does not promise an order.
    /// </summary>
    internal void DragEnded(long now)
    {
        _dragEnded = now;
        if (_active && now - _arrived <= DragGrace) _spent = true;
    }

    internal CornerStep Look(PointerState pointer)
    {
        if (!_active) return default;

        if (!_at.IsNear(pointer.X, pointer.Y))
        {
            _active = false;
            return default;
        }

        // Pressing a button in the corner is using whatever is underneath it: the close
        // button of a maximised window, the sliver that shows the desktop.
        if (pointer.ButtonDown || pointer.FullScreen) _spent = true;

        if (_spent) return new CornerStep(CornerAction.Nothing, Waiting(pointer.Now));

        if (pointer.Held != _setting.Key)
        {
            _since = pointer.Now;

            if (pointer.Now - _arrived > KeyWithin)
            {
                _spent = true;
                return new CornerStep(CornerAction.Nothing, Waiting(pointer.Now));
            }
        }

        // Any movement at all switches a display straight back on, so that one is timed
        // from the hand going still and not from the pointer arriving.
        if (_setting.Action == CornerAction.DisplayOff && (pointer.X, pointer.Y) != (_lastX, _lastY))
            _since = pointer.Now;

        (_lastX, _lastY) = (pointer.X, pointer.Y);

        if (pointer.Held != _setting.Key || pointer.Now - _since < _setting.EffectiveDwell)
            return new CornerStep(CornerAction.Nothing, DwellingEvery);

        _spent = true;
        return new CornerStep(_setting.Action, LeavingEvery);
    }

    private int Waiting(long now) => now - _arrived > ParkedAfter ? ParkedEvery : LeavingEvery;
}
