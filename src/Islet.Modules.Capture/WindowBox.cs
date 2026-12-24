// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Capture;

/// <summary>What a window asked for when something copies the screen.</summary>
internal enum Protection
{
    None = 0,

    /// <summary>It is a black rectangle.</summary>
    Black,

    /// <summary>
    /// It asked to be left out. In the newer kind of capture what is behind it shows; in
    /// the kind used here it came out black like the other.
    /// </summary>
    LeftOut,
}

/// <summary>A window as it was when the screen was frozen.</summary>
/// <param name="CanChoose">False for the ones only listed because they are protected.</param>
internal sealed record WindowBox(IntPtr Handle, ScreenRect Bounds, Protection Protection, bool CanChoose = true);

/// <summary>
/// The windows on the screen, in front first. Read at the same moment as the picture,
/// because by the time somebody points at one, Islet's own window is on top of them all.
/// </summary>
internal static class WindowBoxes
{
    internal static List<WindowBox> Read()
    {
        var found = new List<WindowBox>();
        var window = NativeMethods.GetTopWindow(IntPtr.Zero);

        // The list is being changed by others while it is walked. The limit is so that no
        // accident in it can hold up the thread for good.
        for (var guard = 0; window != IntPtr.Zero && guard < 4096; guard++)
        {
            if (Describe(window) is { } box) found.Add(box);
            window = NativeMethods.GetWindow(window, NativeMethods.GwHwndNext);
        }

        return found;
    }

    /// <summary>The front window at a point.</summary>
    internal static WindowBox? At(IReadOnlyList<WindowBox> windows, int x, int y) =>
        windows.FirstOrDefault(w => w.CanChoose && w.Bounds.Contains(x, y));

    /// <summary>
    /// The sentence to show when something in an area asked not to be captured, or null.
    /// Whether it was covered at the time is not looked into, so it says "may".
    /// </summary>
    internal static string? Warning(IReadOnlyList<WindowBox> windows, ScreenRect area)
    {
        return windows.Any(w => w.Protection != Protection.None && !w.Bounds.Within(area).IsEmpty())
            ? "A program here does not allow pictures of its window, so that part may be black. Islet does not work around that."
            : null;
    }

    /// <summary>For the screen and the screen reader. Never logged.</summary>
    internal static string TitleOf(IntPtr window)
    {
        var text = new char[256];
        var length = NativeMethods.GetWindowText(window, text, text.Length);
        return length > 0 ? new string(text, 0, length) : "A window with no title";
    }

    private static WindowBox? Describe(IntPtr window)
    {
        if (!NativeMethods.IsWindowVisible(window) || NativeMethods.IsIconic(window)) return null;

        // Cloaked: on another virtual desktop, or a store app that Windows has put away.
        // Visible by every other test.
        if (NativeMethods.DwmGetWindowAttribute(window, NativeMethods.DwmwaCloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0)
            return null;

        // The frame as drawn. The other one includes a border nobody can see, about seven
        // pixels wide, and a picture of it has a strip of the desktop down each side.
        if (NativeMethods.DwmGetWindowRect(
                window, NativeMethods.DwmwaExtendedFrameBounds, out var rect, Marshal.SizeOf<NativeMethods.Rect>()) != 0 &&
            !NativeMethods.GetWindowRect(window, out rect))
        {
            return null;
        }

        var bounds = new ScreenRect(rect.Left, rect.Top, rect.Right, rect.Bottom);
        if (bounds.IsEmpty()) return null;

        var protection = !NativeMethods.GetWindowDisplayAffinity(window, out var affinity) || affinity == 0
            ? Protection.None
            : affinity == NativeMethods.AffinityBlack ? Protection.Black : Protection.LeftOut;

        var canChoose = CanChoose(window);
        return canChoose || protection != Protection.None ? new WindowBox(window, bounds, protection, canChoose) : null;
    }

    private static bool CanChoose(IntPtr window)
    {
        var style = NativeMethods.GetWindowLong(window, NativeMethods.GwlExStyle);
        if ((style & (NativeMethods.WsExToolWindow | NativeMethods.WsExTransparent)) != 0) return false;
        if (NativeMethods.GetWindowTextLength(window) == 0) return false;

        // The desktop itself has a title and covers everything.
        var name = new char[16];
        var length = NativeMethods.GetClassName(window, name, name.Length);
        return new string(name, 0, length) is not ("Progman" or "WorkerW");
    }
}
