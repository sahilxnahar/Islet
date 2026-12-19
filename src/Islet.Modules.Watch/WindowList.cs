// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.Watch;

/// <summary>One top-level window, as the picker and the reattacher see it.</summary>
internal sealed record WindowEntry(IntPtr Handle, string Title, string Process)
{
    public override string ToString() => $"{Title} — {Process}";
}

/// <summary>
/// The windows a person could reasonably want to watch.
///
/// The filtering is most of the work. A desktop has somewhere between two hundred
/// and a thousand top-level windows at any moment, and three or four of them are
/// windows in the sense anybody means: the rest are message-only sinks, tooltips
/// that have not been destroyed, the invisible host windows every modern app keeps
/// around, and the suspended shells of store apps the system has parked.
///
/// The one that catches people out is cloaking. A store app that has been suspended,
/// and every virtual desktop you are not currently on, leaves windows that answer
/// yes to IsWindowVisible and have a perfectly good title, and are not on screen at
/// all. DWM knows; nobody else does. Hence DwmGetWindowAttribute.
/// </summary>
internal static class WindowList
{
    /// <summary>
    /// Every visible top-level window with a title, in z-order — frontmost first,
    /// which is where the window somebody just looked at will be.
    /// </summary>
    public static List<WindowEntry> Visible()
    {
        var found = new List<WindowEntry>(16);
        var mine = Interop.GetCurrentProcessId();

        var window = Interop.GetTopWindow(IntPtr.Zero);
        var guard = 0;

        // A z-order walk follows a linked list the window manager is editing while
        // we read it. It has never been seen to loop, but a loop would hang the UI
        // thread, and a ceiling costs one comparison.
        while (window != IntPtr.Zero && guard++ < 4096)
        {
            if (Describe(window, mine) is { } entry) found.Add(entry);
            window = Interop.GetWindow(window, Interop.GwHwndNext);
        }

        return found;
    }

    /// <summary>
    /// The frontmost window matching a saved watch, or null.
    ///
    /// Frontmost rather than any, because z-order is the closest thing to "the one
    /// you mean" when two windows share a title — two Notepad windows, two terminals.
    /// </summary>
    public static WindowEntry? FindMatch(WatchEntry watch)
    {
        ArgumentNullException.ThrowIfNull(watch);

        foreach (var candidate in Visible())
        {
            if (!Matches(watch, candidate)) continue;
            return candidate;
        }

        return null;
    }

    /// <summary>
    /// Whether one window satisfies a watch. Pulled out of the search so the checks
    /// can exercise it without a desktop: it is pure, given an entry.
    /// </summary>
    public static bool Matches(WatchEntry watch, WindowEntry candidate)
    {
        ArgumentNullException.ThrowIfNull(watch);
        ArgumentNullException.ThrowIfNull(candidate);

        if (!WindowPattern.Matches(watch.Pattern, candidate.Title)) return false;

        // No process recorded means the watch was saved against the title alone and
        // should stay that way; narrowing it now would break watches people already
        // have.
        if (string.IsNullOrEmpty(watch.Process)) return true;

        return string.Equals(watch.Process, candidate.Process, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether this handle is still a window worth capturing. Used as the backstop
    /// for a window that goes away without the capture item hearing about it.
    /// </summary>
    public static bool StillThere(IntPtr window) =>
        window != IntPtr.Zero && Interop.IsWindow(window) && Interop.IsWindowVisible(window);

    private static WindowEntry? Describe(IntPtr window, uint ownProcessId)
    {
        if (!Interop.IsWindowVisible(window)) return null;

        var style = Interop.GetWindowLong(window, Interop.GwlStyle);
        if ((style & Interop.WsVisible) == 0) return null;

        // A child window is somebody else's content, not a window in its own right,
        // and GetTopWindow(null) should not return one — but a misbehaving app can
        // reparent after the fact.
        if ((style & Interop.WsChild) != 0) return null;

        var exStyle = Interop.GetWindowLong(window, Interop.GwlExStyle);
        if ((exStyle & Interop.WsExToolWindow) != 0) return null;

        // Cloaked: on another virtual desktop, or a suspended store app. Visible by
        // every other measure and not on the screen.
        if (Interop.DwmGetWindowAttribute(window, Interop.DwmwaCloaked, out var cloaked, sizeof(int)) == 0 &&
            cloaked != 0)
        {
            return null;
        }

        var length = Interop.GetWindowTextLength(window);
        if (length <= 0) return null;

        var buffer = new char[length + 1];
        var written = Interop.GetWindowText(window, buffer, buffer.Length);
        if (written <= 0) return null;

        var title = new string(buffer, 0, written).Trim();
        if (title.Length == 0) return null;

        _ = Interop.GetWindowThreadProcessId(window, out var processId);

        // Islet's own windows, including the island itself. Watching the island in
        // the island is a feedback loop with a frame rate.
        if (processId == ownProcessId) return null;

        return new WindowEntry(window, title, ProcessName(processId));
    }

    private static string ProcessName(uint processId)
    {
        if (processId == 0) return string.Empty;

        var handle = Interop.OpenProcess(Interop.ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero) return string.Empty;

        try
        {
            var buffer = new char[260];
            var size = buffer.Length;
            if (!Interop.QueryFullProcessImageName(handle, 0, buffer, ref size)) return string.Empty;

            var path = new string(buffer, 0, size);
            return Path.GetFileNameWithoutExtension(path);
        }
        finally
        {
            Interop.CloseHandle(handle);
        }
    }
}
