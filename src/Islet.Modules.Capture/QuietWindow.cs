// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Capture;

/// <summary>
/// A small window that says something and never takes the keyboard: not when it appears and
/// not when it is clicked. Somebody may be typing.
/// </summary>
internal abstract class QuietWindow : Window
{
    private readonly ScreenInfo? _screen;

    protected QuietWindow(ScreenInfo? screen)
    {
        _screen = screen;

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;

        Look.Dress(this);
        Background = Brushes.Transparent;

        // On the right screen before it is measured, because the screen decides its size.
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            var style = NativeMethods.GetWindowLong(handle, NativeMethods.GwlExStyle);
            _ = NativeMethods.SetWindowLong(
                handle, NativeMethods.GwlExStyle, style | NativeMethods.WsExNoActivate | NativeMethods.WsExToolWindow);
            if (_screen is not null) Screens.MoveWindowTo(handle, _screen);

            // It may have been measured already, and then nothing else would bring it to its
            // corner after the move.
            Place();
        };

        SizeChanged += (_, _) => Place();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place);
    }

    /// <summary>Where it goes, in pixels, for the size it turned out to be.</summary>
    protected abstract (int X, int Y) Spot(ScreenRect work, int width, int height, int margin);

    private void Place()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (_screen is null || ActualHeight <= 0 || handle == IntPtr.Zero) return;

        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var width = (int)Math.Ceiling(ActualWidth * scale);
        var height = (int)Math.Ceiling(ActualHeight * scale);
        MoveTo(Spot(_screen.WorkArea, width, height, (int)Math.Round(Space.Lg * scale)));
    }

    protected void MoveTo((int X, int Y) spot) => NativeMethods.SetWindowPos(
        new WindowInteropHelper(this).Handle, IntPtr.Zero, spot.X, spot.Y, 0, 0,
        NativeMethods.SwpNoSize | NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate);
}
