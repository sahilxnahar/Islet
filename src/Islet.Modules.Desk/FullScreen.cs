// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Desk;

/// <summary>Whether what is in front has taken the whole screen.</summary>
internal static class FullScreen
{
    /// <summary>
    /// Shell windows that are the size of the screen and are not programs: the desktop
    /// itself, and Task View. Leaving them out is also what lets a second push into the
    /// same corner bring the windows back after the first one showed the desktop.
    /// </summary>
    private static readonly string[] Shell =
    [
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "XamlExplorerHostIslandWindow",
        "MultitaskingViewFrame",
        "ForegroundStaging",
        "Windows.UI.Core.CoreWindow",
    ];

    /// <summary>The rule on its own. A maximised window with a title bar is not full screen,
    /// even where the taskbar hides itself and the window reaches every edge.</summary>
    internal static bool Is(ScreenRect window, ScreenRect screen, uint style, string className)
    {
        if (Array.IndexOf(Shell, className) >= 0) return false;

        var ordinary = (style & NativeMethods.WsMaximize) != 0 &&
                       (style & NativeMethods.WsCaption) == NativeMethods.WsCaption;

        return !ordinary && screen.FitsInside(window);
    }

    internal static bool IsInFront()
    {
        var window = NativeMethods.GetForegroundWindow();
        if (window == IntPtr.Zero || !NativeMethods.GetWindowRect(window, out var r)) return false;

        const uint nearest = 2;
        var info = new NativeMethods.MonitorInfo { Size = Marshal.SizeOf<NativeMethods.MonitorInfo>() };
        if (!NativeMethods.GetMonitorInfo(NativeMethods.MonitorFromWindow(window, nearest), ref info)) return false;

        return Is(
            new ScreenRect(r.Left, r.Top, r.Right, r.Bottom),
            new ScreenRect(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom),
            (uint)NativeMethods.GetWindowLong(window, NativeMethods.GwlStyle),
            NativeMethods.ClassOf(window));
    }
}
