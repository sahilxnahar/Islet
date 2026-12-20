// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Islet.Modules.Snap;

/// <summary>
/// The handful of things this module's own windows have to say to Windows
/// directly, because WPF has no property for any of them.
/// </summary>
internal static class Overlay
{
    /// <summary>
    /// Marks a window as a tool window, which keeps it out of the task bar, out of
    /// Alt+Tab — and out of this module's own switcher, which is the one that
    /// matters here: a window switcher that lists itself is a window switcher with
    /// a bug in it, and the rule that keeps it out is the same rule that keeps
    /// everybody else's floating palettes out.
    /// </summary>
    internal static void MakeToolWindow(Window window)
    {
        var handle = HandleOf(window);
        if (handle == IntPtr.Zero) return;

        var exStyle = NativeMethods.GetWindowLong(handle, NativeMethods.GwlExStyle);
        NativeMethods.SetWindowLong(handle, NativeMethods.GwlExStyle, exStyle | NativeMethods.WsExToolWindow);
    }

    /// <summary>
    /// Marks a window as one that is never activated. It still receives mouse
    /// clicks — that is the whole point — but clicking it does not take the
    /// keyboard away from whatever had it.
    ///
    /// WPF's <c>ShowActivated="False"</c> only covers the first time a window is
    /// shown; without <c>WS_EX_NOACTIVATE</c> the second click on the tab strip
    /// would steal focus from the window the first click just raised.
    /// </summary>
    internal static void MakeNeverActivated(Window window)
    {
        var handle = HandleOf(window);
        if (handle == IntPtr.Zero) return;

        var exStyle = NativeMethods.GetWindowLong(handle, NativeMethods.GwlExStyle);
        NativeMethods.SetWindowLong(
            handle, NativeMethods.GwlExStyle,
            exStyle | NativeMethods.WsExNoActivate | NativeMethods.WsExToolWindow);
    }

    /// <summary>
    /// Asks DWM for rounded corners.
    ///
    /// The rest of Islet's overlays get their corners from
    /// <c>AllowsTransparency="True"</c> and a rounded <c>Border</c>, which also
    /// buys a drop shadow. The switcher cannot do that: a transparent WPF window
    /// is <c>WS_EX_LAYERED</c>, and DWM will not compose a live thumbnail onto a
    /// layered window — it registers without complaint and then draws nothing.
    /// So the switcher is opaque and the corners come from the compositor instead.
    /// On Windows 10 the attribute is unknown, the call fails, and the window has
    /// square corners, which is what Windows 10 looks like anyway.
    /// </summary>
    internal static void RoundCorners(Window window)
    {
        var handle = HandleOf(window);
        if (handle == IntPtr.Zero) return;

        var preference = NativeMethods.DwmwcpRound;
        NativeMethods.DwmSetWindowAttribute(
            handle, NativeMethods.DwmwaWindowCornerPreference, ref preference, sizeof(int));
    }

    /// <summary>
    /// Puts one of our windows at a rectangle given in physical pixels, without
    /// activating it.
    ///
    /// Deliberately not WPF's <c>Left</c> and <c>Top</c>. Those are in
    /// device-independent units converted with the DPI of the monitor the window
    /// is on <i>at that moment</i>, so a figure worked out for a 150% monitor
    /// lands in the wrong place while the window still sits on a 100% one. Setting
    /// the position in physical pixels and letting Windows send WM_DPICHANGED
    /// afterwards is the only ordering that is right on every machine.
    /// </summary>
    internal static void PlaceAt(Window window, NativeMethods.Rect rect)
    {
        var handle = HandleOf(window);
        if (handle == IntPtr.Zero) return;

        NativeMethods.SetWindowPos(
            handle, NativeMethods.HwndTopmost,
            rect.Left, rect.Top, rect.Width, rect.Height,
            NativeMethods.SwpNoActivate | NativeMethods.SwpShowWindow);
    }

    /// <summary>
    /// Where a visual sits, in the client coordinates of its window and in physical
    /// pixels — which is the one coordinate system a DWM thumbnail understands.
    ///
    /// <c>PointToScreen</c> does the DPI arithmetic for us; the client origin is
    /// then subtracted, because a window's client area and its outer rectangle are
    /// not the same place even for a borderless window.
    /// </summary>
    internal static bool TryClientRectOf(Window window, FrameworkElement element, out NativeMethods.Rect rect)
    {
        rect = default;

        if (window is null || element is null) return false;
        if (!element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0) return false;

        var handle = HandleOf(window);
        if (handle == IntPtr.Zero) return false;

        try
        {
            var topLeft = element.PointToScreen(new Point(0, 0));
            var bottomRight = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));

            var origin = default(NativeMethods.Point);
            if (!NativeMethods.ClientToScreen(handle, ref origin)) return false;

            rect = new NativeMethods.Rect
            {
                Left = (int)Math.Round(topLeft.X) - origin.X,
                Top = (int)Math.Round(topLeft.Y) - origin.Y,
                Right = (int)Math.Round(bottomRight.X) - origin.X,
                Bottom = (int)Math.Round(bottomRight.Y) - origin.Y,
            };

            return rect.Width > 0 && rect.Height > 0;
        }
        catch (InvalidOperationException)
        {
            // PointToScreen throws for a visual that is not connected to a
            // presentation source — which happens for one layout pass while a row
            // is being recycled. Skipping that row this time is correct.
            return false;
        }
    }

    /// <summary>The work area of the monitor the pointer is on, in physical pixels.</summary>
    internal static NativeMethods.Rect WorkAreaUnderCursor()
    {
        if (NativeMethods.GetCursorPos(out var cursor))
        {
            var monitor = NativeMethods.MonitorFromPoint(cursor, NativeMethods.MonitorDefaultToNearest);
            if (monitor != IntPtr.Zero)
            {
                var info = new NativeMethods.MonitorInfo
                {
                    cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MonitorInfo>(),
                };

                if (NativeMethods.GetMonitorInfo(monitor, ref info)) return info.rcWork;
            }
        }

        var fallback = SystemParameters.WorkArea;
        return new NativeMethods.Rect
        {
            Left = (int)fallback.Left,
            Top = (int)fallback.Top,
            Right = (int)fallback.Right,
            Bottom = (int)fallback.Bottom,
        };
    }

    /// <summary>The DPI scale a window is being drawn at, for sizes worked out in physical pixels.</summary>
    internal static double ScaleOf(Visual window) => VisualTreeHelper.GetDpi(window).DpiScaleX;

    internal static IntPtr HandleOf(Window window) =>
        window is null ? IntPtr.Zero : new WindowInteropHelper(window).Handle;
}
