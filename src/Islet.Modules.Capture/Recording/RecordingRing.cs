// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Capture.Recording;

/// <summary>
/// A line round the area being recorded, just outside it. Windows draws one of its own, and
/// for an area it is round the whole screen, which does not say which part.
///
/// It is a window with a hole in it, so clicks and drags in the area go where they always do.
/// </summary>
internal sealed class RecordingRing : Window
{
    private const double Thickness = 3;

    private readonly ScreenInfo _screen;
    private readonly ScreenRect _area;

    internal RecordingRing(ScreenInfo screen, ScreenRect area)
    {
        (_screen, _area) = (screen, area);

        Title = "Islet: the area being recorded";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        IsHitTestVisible = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = new SolidColorBrush(Color.FromRgb(0xE5, 0x1C, 0x23));

        LeftOut.Of(this);
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            var style = NativeMethods.GetWindowLong(handle, NativeMethods.GwlExStyle);
            _ = NativeMethods.SetWindowLong(handle, NativeMethods.GwlExStyle, style | NativeMethods.WsExNoActivate | NativeMethods.WsExToolWindow);
            Place();
        };
        Loaded += (_, _) => Place();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place);
    }

    /// <summary>Its outer edge, in desktop pixels.</summary>
    internal static ScreenRect Outside(ScreenRect area, int thick) =>
        new(area.Left - thick, area.Top - thick, area.Right + thick, area.Bottom + thick);

    private void Place()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        var thick = Math.Max(2, (int)Math.Round(Thickness * _screen.Scale));
        var outside = Outside(_area, thick);
        NativeMethods.SetWindowPos(
            handle, IntPtr.Zero, outside.Left, outside.Top, outside.Width, outside.Height, NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate);

        var whole = NativeMethods.CreateRectRgn(0, 0, outside.Width, outside.Height);
        var hole = NativeMethods.CreateRectRgn(thick, thick, outside.Width - thick, outside.Height - thick);
        const int WithoutTheOther = 4;
        _ = NativeMethods.CombineRgn(whole, whole, hole, WithoutTheOther);
        NativeMethods.DeleteObject(hole);

        // Windows owns the first one from here, unless it says no.
        if (NativeMethods.SetWindowRgn(handle, whole, true) == 0) NativeMethods.DeleteObject(whole);
    }
}
