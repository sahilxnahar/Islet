// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Shelf;

/// <summary>
/// Puts a window on the monitor the pointer is on. The shelf and the scratchpad are
/// for the screen you are working at, not for whichever one Windows calls primary.
/// </summary>
internal static class Placement
{
    /// <summary>
    /// Moves the window to that monitor and returns its work area in the units Left
    /// and Top want. In that order: WPF converts them with the scale of the monitor
    /// the window is on at the time. See <see cref="Screens.MoveWindowTo"/>.
    /// </summary>
    internal static Rect MoveToCursorScreen(Window window)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();

        if (Screens.FromCursor() is not { } screen || !Screens.MoveWindowTo(handle, screen))
            return SystemParameters.WorkArea;

        var dpi = VisualTreeHelper.GetDpi(window);
        var area = screen.WorkArea;

        return new Rect(
            area.Left / dpi.DpiScaleX, area.Top / dpi.DpiScaleY,
            area.Width / dpi.DpiScaleX, area.Height / dpi.DpiScaleY);
    }
}