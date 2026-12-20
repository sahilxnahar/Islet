// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Snap;

/// <summary>
/// Several windows sharing one patch of screen, with a strip of tabs above them —
/// browser tabs, for applications that have none of their own.
///
/// <b>Nothing here reparents anything, and that is the design.</b> The obvious
/// way to build this is <c>SetParent</c>: make the other application's window a
/// child of a frame of ours and let the frame draw the tabs. It is also the way
/// that breaks the applications it is used on, and the harness in this module
/// measured four of the reasons on this machine rather than taking them on trust
/// — they are written up in the README under "Window tabs: what was tried". The
/// short version is that a reparented window loses its DPI handling, has its
/// input queue welded to ours so that either program hanging freezes the other,
/// keeps the window styles that say it is still a top-level window, and — the one
/// that settles it — is destroyed outright when the parent window goes away,
/// without its own application being asked and without its documents being saved.
/// A tab group that loses someone's work when Islet is closed is worse than no
/// tab group.
///
/// So this is the honest version. A group is a list of windows and one rectangle.
/// The active window is moved to that rectangle and raised; the others are
/// minimised. Switching tabs swaps which is which. Every window stays a top-level
/// window of its own application the whole time, in a state that application and
/// its user both already understand, and if Islet vanishes mid-session the worst
/// that is left behind is some minimised windows.
/// </summary>
internal sealed class TabGroup
{
    /// <summary>How tall the strip of tabs is, in physical pixels at 100%.</summary>
    internal const int StripHeight = 34;

    private readonly List<IntPtr> _members = [];

    private NativeMethods.Rect _area;
    private IntPtr _active;

    /// <summary>Raised whenever the membership or the active tab changes.</summary>
    internal event EventHandler? Changed;

    /// <summary>The windows in the group, dead handles already dropped.</summary>
    internal IReadOnlyList<IntPtr> Members
    {
        get
        {
            Prune();
            return _members;
        }
    }

    internal IntPtr Active => _active;

    internal bool IsEmpty => Members.Count == 0;

    /// <summary>The whole patch the group owns: the strip and the windows under it.</summary>
    internal NativeMethods.Rect Area => _area;

    /// <summary>Where the strip of tabs goes — the top of the area.</summary>
    internal NativeMethods.Rect StripArea => new()
    {
        Left = _area.Left,
        Top = _area.Top,
        Right = _area.Right,
        Bottom = _area.Top + ScaledStripHeight(),
    };

    /// <summary>Where the windows go — everything below the strip.</summary>
    internal NativeMethods.Rect WindowArea => new()
    {
        Left = _area.Left,
        Top = _area.Top + ScaledStripHeight(),
        Right = _area.Right,
        Bottom = _area.Bottom,
    };

    // ------------------------------------------------------------------

    /// <summary>
    /// Puts a window in the group. The first one decides where the group lives:
    /// its current rectangle becomes the area, and it shuffles down to make room
    /// for the strip rather than the strip covering its title bar.
    /// </summary>
    internal bool Add(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) return false;
        if (!WindowList.IsSwitchable(hwnd)) return false;
        if (_members.Contains(hwnd)) return false;

        Prune();

        if (_members.Count == 0)
        {
            var frame = WindowSnapper.VisibleFrame(hwnd);
            if (frame.Width <= 0 || frame.Height <= 0) return false;

            _area = frame;
        }

        _members.Add(hwnd);

        Activate(hwnd, giveFocus: false);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Takes a window out. It is left exactly where it is — a window that was just
    /// removed from a group is one the user wants back, so un-minimising it is the
    /// right thing and moving it somewhere else is not.
    /// </summary>
    internal bool Remove(IntPtr hwnd)
    {
        if (!_members.Remove(hwnd)) return false;

        if (NativeMethods.IsWindow(hwnd) && NativeMethods.IsIconic(hwnd))
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SwRestore);
        }

        if (_active == hwnd)
        {
            _active = IntPtr.Zero;
            Prune();
            if (_members.Count > 0) Activate(_members[0], giveFocus: false);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Breaks up the group.
    ///
    /// The windows are left as they are: the active one where it is, the others
    /// minimised. Restoring all of them would drop four windows on top of each
    /// other in one rectangle, which is a worse state than the one the user asked
    /// to leave, and each of them is one click away in the task bar.
    /// </summary>
    internal void Clear()
    {
        _members.Clear();
        _active = IntPtr.Zero;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Shows one window of the group and puts the rest away.
    /// </summary>
    /// <param name="giveFocus">
    /// True for the keyboard route, where the window being switched to should have
    /// the keyboard. False when a tab was clicked: the strip is a
    /// <c>WS_EX_NOACTIVATE</c> window and has not taken focus itself, so taking it
    /// from wherever it was would be a surprise.
    /// </param>
    internal bool Activate(IntPtr hwnd, bool giveFocus)
    {
        Prune();

        if (!_members.Contains(hwnd)) return false;
        if (!NativeMethods.IsWindow(hwnd)) return false;

        // A minimised or maximised window ignores SetWindowPos — the same rule the
        // snapper lives by — so it comes back to normal before it is moved.
        if (NativeMethods.IsIconic(hwnd) || NativeMethods.IsZoomed(hwnd))
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SwRestore);
        }

        WindowSnapper.SetVisibleFrame(hwnd, WindowArea);

        if (giveFocus) WindowActions.Activate(hwnd);
        else WindowActions.Raise(hwnd);

        foreach (var other in _members)
        {
            if (other == hwnd) continue;
            WindowActions.Minimise(other);
        }

        _active = hwnd;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>The next tab along, wrapping — which is what every tab strip does.</summary>
    internal bool Step(int by, bool giveFocus)
    {
        Prune();
        if (_members.Count == 0) return false;

        var index = _members.IndexOf(_active);
        if (index < 0) index = 0;

        var next = ((index + by) % _members.Count + _members.Count) % _members.Count;
        return Activate(_members[next], giveFocus);
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// The strip's height in physical pixels on the monitor the group is on. A
    /// fixed 34 physical pixels would be a sliver on a 200% display and a band on
    /// a 100% one.
    /// </summary>
    private int ScaledStripHeight()
    {
        var screen = ScreenOfArea();
        var scale = screen?.Scale ?? 1.0;

        return (int)Math.Round(StripHeight * scale, MidpointRounding.AwayFromZero);
    }

    private ScreenInfo? ScreenOfArea()
    {
        var point = new NativeMethods.Point
        {
            X = _area.Left + (_area.Width / 2),
            Y = _area.Top + 1,
        };

        var monitor = NativeMethods.MonitorFromPoint(point, NativeMethods.MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero) return null;

        foreach (var screen in Screens.All())
        {
            if (screen.Handle == monitor) return screen;
        }

        return null;
    }

    /// <summary>
    /// Drops windows that have closed. Without this a group keeps a dead handle
    /// for ever, and a recycled one would quietly join somebody's tab group.
    /// </summary>
    private void Prune()
    {
        for (var i = _members.Count - 1; i >= 0; i--)
        {
            if (NativeMethods.IsWindow(_members[i])) continue;

            if (_members[i] == _active) _active = IntPtr.Zero;
            _members.RemoveAt(i);
        }
    }
}
