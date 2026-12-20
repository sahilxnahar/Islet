// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.


namespace Islet.Modules.Snap;

/// <summary>Why a window was left where it was. Returned so the log can say.</summary>
internal enum SnapOutcome
{
    Moved,
    NoForegroundWindow,
    NotAWindowToMove,
    NotResizable,
    NoMonitor,
    NothingRemembered,
    Failed,
}

/// <summary>
/// Moves the foreground window, and remembers where it was.
///
/// Three things here are easy to get wrong and invisible when you do:
///
/// 1. The monitor. A snap has to use the work area of the monitor the window is
///    actually on, from MonitorFromWindow, not the primary screen. Using the
///    primary screen works perfectly on a single-monitor machine and throws every
///    window onto the laptop display on a docked one.
///
/// 2. The frame. Since Vista a standard window's GetWindowRect is larger than
///    what DWM paints — the invisible resize border, around 7 physical pixels a
///    side at 100%. Setting GetWindowRect to the work area leaves that much blank
///    at the screen edge and overlaps the neighbour by twice it. The fix is to
///    measure the difference with DWMWA_EXTENDED_FRAME_BOUNDS and set the outer
///    rectangle to the target grown by it.
///
/// 3. The state. A minimised window has a meaningless rectangle and a maximised
///    one ignores SetWindowPos, so both are restored first.
///
/// The work area also happens to be how Islet's own menu bar is respected: the
/// bar registers as an appbar, which takes its strip out of rcWork for everybody.
/// </summary>
internal sealed class WindowSnapper
{
    /// <summary>What a window looked like before this module first moved it.</summary>
    private readonly record struct Memory(NativeMethods.Rect Original, bool WasMaximised, NativeMethods.Rect Snapped);

    private readonly Dictionary<IntPtr, Memory> _memory = [];

    /// <summary>
    /// Window classes that are a desktop or a shell surface rather than somebody's
    /// window. Progman and WorkerW are the desktop itself; moving either rearranges
    /// the icons' host and is never what was meant.
    /// </summary>
    private static readonly string[] ShellClasses =
    [
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow",
        "MultitaskingViewFrame",
        "ForegroundStaging",
        "XamlExplorerHostIslandWindow",
    ];

    /// <summary>Snaps whatever is in front. Everything else is a no-op with a reason.</summary>
    internal SnapOutcome Snap(SnapPosition position, int gap)
    {
        var hwnd = NativeMethods.GetForegroundWindow();
        return Snap(hwnd, position, gap);
    }

    internal SnapOutcome Snap(IntPtr hwnd, SnapPosition position, int gap)
    {
        if (hwnd == IntPtr.Zero) return SnapOutcome.NoForegroundWindow;
        if (!IsSnappable(hwnd)) return SnapOutcome.NotAWindowToMove;

        if (!SnapPositions.MovesOnly(position) && !IsResizable(hwnd))
        {
            return SnapOutcome.NotResizable;
        }

        if (position == SnapPosition.Restore) return Restore(hwnd);

        // Remember where it was before anything changes it, including before the
        // restore-from-minimised below: that is the rectangle the user wants back.
        Remember(hwnd);

        // A minimised window's rectangle is off-screen nonsense and a maximised one
        // ignores SetWindowPos outright, so both come back to normal first.
        if (NativeMethods.IsIconic(hwnd) || NativeMethods.IsZoomed(hwnd))
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SwRestore);
        }

        if (position == SnapPosition.Maximise)
        {
            // A real maximise rather than a work-area-sized window: the restore
            // button then does the right thing and the window knows it is maximised.
            var maximised = NativeMethods.ShowWindow(hwnd, NativeMethods.SwMaximize);
            if (maximised && NativeMethods.GetWindowRect(hwnd, out var after)) RecordSnapped(hwnd, after);

            return maximised ? SnapOutcome.Moved : SnapOutcome.Failed;
        }

        if (!TryGetWorkArea(hwnd, out var work)) return SnapOutcome.NoMonitor;

        NativeMethods.Rect target;

        if (position == SnapPosition.Centre)
        {
            if (!TryGetVisibleFrame(hwnd, out var frame)) return SnapOutcome.Failed;
            target = SnapLayout.Centred(work, frame.Width, frame.Height);
        }
        else
        {
            target = SnapLayout.For(position, work, gap);
        }

        return Apply(hwnd, target) ? SnapOutcome.Moved : SnapOutcome.Failed;
    }

    /// <summary>Puts a window back where it was before this module first touched it.</summary>
    private SnapOutcome Restore(IntPtr hwnd)
    {
        if (!_memory.TryGetValue(hwnd, out var memory)) return SnapOutcome.NothingRemembered;

        _memory.Remove(hwnd);

        if (NativeMethods.IsIconic(hwnd)) NativeMethods.ShowWindow(hwnd, NativeMethods.SwRestore);

        if (memory.WasMaximised)
        {
            return NativeMethods.ShowWindow(hwnd, NativeMethods.SwMaximize)
                ? SnapOutcome.Moved
                : SnapOutcome.Failed;
        }

        if (NativeMethods.IsZoomed(hwnd)) NativeMethods.ShowWindow(hwnd, NativeMethods.SwRestore);

        // The remembered rectangle is an outer one, straight from GetWindowRect,
        // so it goes back exactly as it came — no frame arithmetic either way.
        var ok = NativeMethods.SetWindowPos(
            hwnd, IntPtr.Zero,
            memory.Original.Left, memory.Original.Top,
            memory.Original.Width, memory.Original.Height,
            NativeMethods.SwpNoZOrder | NativeMethods.SwpNoOwnerZOrder | NativeMethods.SwpNoActivate);

        return ok ? SnapOutcome.Moved : SnapOutcome.Failed;
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Sets the window so that the rectangle DWM paints is <paramref name="target"/>,
    /// growing the outer rectangle by the invisible border first.
    /// </summary>
    private bool Apply(IntPtr hwnd, NativeMethods.Rect target)
    {
        var ok = SetVisibleFrame(hwnd, target);

        if (ok && NativeMethods.GetWindowRect(hwnd, out var after)) RecordSnapped(hwnd, after);

        return ok;
    }

    /// <summary>
    /// Puts a window so that the rectangle DWM paints is exactly
    /// <paramref name="target"/>, and remembers nothing about having done so.
    ///
    /// The frame arithmetic is the whole value here, and the tab strip needs it as
    /// much as a snap does: without it, every window in a tab group sits seven
    /// physical pixels off from every other one and switching tabs visibly
    /// shuffles the contents.
    /// </summary>
    internal static bool SetVisibleFrame(IntPtr hwnd, NativeMethods.Rect target)
    {
        var margin = FrameMargin(hwnd);

        var x = target.Left - margin.Left;
        var y = target.Top - margin.Top;
        var width = target.Width + margin.Left + margin.Right;
        var height = target.Height + margin.Top + margin.Bottom;

        return NativeMethods.SetWindowPos(
            hwnd, IntPtr.Zero, x, y, width, height,
            NativeMethods.SwpNoZOrder | NativeMethods.SwpNoOwnerZOrder | NativeMethods.SwpNoActivate
            | NativeMethods.SwpNoCopyBits);
    }

    /// <summary>The rectangle a user sees for this window. Public to the module for the tab strip.</summary>
    internal static NativeMethods.Rect VisibleFrame(IntPtr hwnd) =>
        TryGetVisibleFrame(hwnd, out var frame) ? frame : default;

    /// <summary>
    /// How much bigger GetWindowRect is than what DWM actually paints, per edge.
    ///
    /// Zero on anything DWM will not answer for — a window with no composited
    /// frame has no invisible border either, so zero is the right answer rather
    /// than a fallback.
    /// </summary>
    private static NativeMethods.Rect FrameMargin(IntPtr hwnd)
    {
        var empty = default(NativeMethods.Rect);

        if (!NativeMethods.GetWindowRect(hwnd, out var outer)) return empty;
        if (!TryGetExtendedFrame(hwnd, out var frame)) return empty;

        var margin = new NativeMethods.Rect
        {
            Left = frame.Left - outer.Left,
            Top = frame.Top - outer.Top,
            Right = outer.Right - frame.Right,
            Bottom = outer.Bottom - frame.Bottom,
        };

        // A negative margin would mean DWM paints outside the window rectangle,
        // which does not happen; if a shell extension reports one anyway, ignoring
        // it is better than moving the window by a bogus amount.
        if (margin.Left < 0 || margin.Top < 0 || margin.Right < 0 || margin.Bottom < 0) return empty;

        return margin;
    }

    /// <summary>The rectangle the user sees, which is what a snap is really aiming at.</summary>
    private static bool TryGetVisibleFrame(IntPtr hwnd, out NativeMethods.Rect frame)
    {
        if (TryGetExtendedFrame(hwnd, out frame)) return true;
        return NativeMethods.GetWindowRect(hwnd, out frame);
    }

    private static bool TryGetExtendedFrame(IntPtr hwnd, out NativeMethods.Rect frame)
    {
        var size = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.Rect>();
        var hr = NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DwmwaExtendedFrameBounds, out frame, size);

        if (hr == 0 && frame.Width > 0 && frame.Height > 0) return true;

        frame = default;
        return false;
    }

    /// <summary>
    /// The work area of the monitor the window is on — not the primary monitor,
    /// and not the full monitor rectangle: rcWork is what is left after the
    /// taskbar and every registered appbar, Islet's own menu bar included.
    /// </summary>
    private static bool TryGetWorkArea(IntPtr hwnd, out NativeMethods.Rect work)
    {
        work = default;

        var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero) return false;

        var info = new NativeMethods.MonitorInfo
        {
            cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MonitorInfo>(),
        };

        if (!NativeMethods.GetMonitorInfo(monitor, ref info)) return false;
        if (info.rcWork.Width <= 0 || info.rcWork.Height <= 0) return false;

        work = info.rcWork;
        return true;
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Whether this is somebody's window rather than the desktop, a shell surface,
    /// a child, a palette or something Windows is keeping alive off-screen.
    /// </summary>
    internal static bool IsSnappable(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (!NativeMethods.IsWindow(hwnd) || !NativeMethods.IsWindowVisible(hwnd)) return false;
        if (hwnd == NativeMethods.GetShellWindow() || hwnd == NativeMethods.GetDesktopWindow()) return false;

        var style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlStyle);
        if ((style & NativeMethods.WsChild) != 0) return false;

        // Deliberately NOT a WS_DISABLED check, which is the obvious way to skip a
        // window stuck behind its own modal dialog and is wrong on Windows 11:
        // File Explorer's frame carries WS_DISABLED permanently — input goes to
        // the XAML island inside it — so that rule refuses to snap the single most
        // commonly snapped window on the machine. Verified against a live Explorer
        // window: visible, usable, IsWindowEnabled false.
        var exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlExStyle);

        // Palettes and floating toolbars, and anything built never to take focus:
        // these are positioned by their owner and moving them looks like a bug.
        if ((exStyle & NativeMethods.WsExToolWindow) != 0) return false;
        if ((exStyle & NativeMethods.WsExNoActivate) != 0) return false;

        if (IsShellClass(hwnd)) return false;
        if (IsCloaked(hwnd)) return false;

        return true;
    }

    /// <summary>
    /// A window without a resizable frame cannot be made half a screen wide. Some
    /// will accept SetWindowPos and snap back; most simply ignore it, which looks
    /// like the shortcut not working.
    /// </summary>
    private static bool IsResizable(IntPtr hwnd)
    {
        var style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlStyle);
        return (style & NativeMethods.WsThickFrame) != 0;
    }

    private static bool IsShellClass(IntPtr hwnd)
    {
        var buffer = new char[256];
        var length = NativeMethods.GetClassName(hwnd, buffer, buffer.Length);
        if (length <= 0) return false;

        var name = new string(buffer, 0, length);
        return Array.Exists(ShellClasses, c => string.Equals(c, name, StringComparison.Ordinal));
    }

    /// <summary>
    /// Store-app windows are not destroyed when they close, only cloaked. They are
    /// still visible windows with real rectangles, and snapping one moves something
    /// nobody can see.
    /// </summary>
    private static bool IsCloaked(IntPtr hwnd)
    {
        var hr = NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DwmwaCloaked, out int cloaked, sizeof(int));
        return hr == 0 && cloaked != 0;
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Records the pre-snap rectangle, unless the window is still sitting exactly
    /// where this module last put it.
    ///
    /// That condition is the whole trick: snapping left, then right, then asking
    /// for the original size has to give the size it had before the first snap,
    /// not the left half. But a window the user has since dragged or resized
    /// themselves is a new starting point, and remembering the stale one would
    /// restore it somewhere it has not been for an hour.
    /// </summary>
    private void Remember(IntPtr hwnd)
    {
        if (!NativeMethods.GetWindowRect(hwnd, out var current)) return;

        var maximised = NativeMethods.IsZoomed(hwnd);

        if (_memory.TryGetValue(hwnd, out var existing) && SameRect(existing.Snapped, current))
        {
            return;
        }

        // A minimised window's rectangle is meaningless, so there is nothing worth
        // remembering; leave whatever was there from before it was minimised.
        if (NativeMethods.IsIconic(hwnd)) return;

        Prune();
        _memory[hwnd] = new Memory(current, maximised, current);
    }

    private void RecordSnapped(IntPtr hwnd, NativeMethods.Rect snapped)
    {
        if (_memory.TryGetValue(hwnd, out var memory))
        {
            _memory[hwnd] = memory with { Snapped = snapped };
        }
    }

    private static bool SameRect(NativeMethods.Rect a, NativeMethods.Rect b) =>
        a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

    /// <summary>
    /// Drops handles whose windows have gone. Without this the dictionary grows
    /// for the life of the process, and worse, a recycled handle would inherit a
    /// dead window's remembered rectangle.
    /// </summary>
    private void Prune()
    {
        if (_memory.Count < 64) return;

        foreach (var hwnd in _memory.Keys.ToArray())
        {
            if (!NativeMethods.IsWindow(hwnd)) _memory.Remove(hwnd);
        }
    }

    internal void Forget() => _memory.Clear();

    /// <summary>For the log. Says nothing about which window or what it is called.</summary>
    internal static string Describe(SnapOutcome outcome) => outcome switch
    {
        SnapOutcome.Moved => "moved",
        SnapOutcome.NoForegroundWindow => "nothing is in front",
        SnapOutcome.NotAWindowToMove => "the window in front is not one to move",
        SnapOutcome.NotResizable => "the window in front cannot be resized",
        SnapOutcome.NoMonitor => "its monitor could not be read",
        SnapOutcome.NothingRemembered => "no earlier size is remembered for it",
        _ => "Windows refused the move",
    };

    internal static void Log(SnapPosition position, SnapOutcome outcome)
    {
        if (outcome == SnapOutcome.Moved) return;

        Islet.Core.Log.Write($"snap: {position} did nothing — {Describe(outcome)}");
    }
}
