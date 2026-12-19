// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Display;

/// <summary>
/// A black sheet over one screen, for the dimming the hardware cannot do.
///
/// It does not touch the backlight, so it saves no power and does not help a
/// screen that is physically too bright. What it does do is work everywhere: on a
/// desktop monitor with DDC/CI switched off in its menu, and below the floor a
/// panel will go to, which on many monitors is still too bright in a dark room.
///
/// Two things it must never do. It must never swallow a click, or the screen
/// becomes a sheet of glass over the desktop — WS_EX_TRANSPARENT sends every input
/// straight through. And it must never go fully black: <see cref="MaximumDim"/>
/// caps it well short, because a person who cannot see the screen cannot find the
/// control that turns it off.
/// </summary>
internal sealed partial class DimOverlay : IDisposable
{
    /// <summary>
    /// The darkest this will ever go. Deliberately not 1.0: the way out of a
    /// mistake has to stay visible.
    /// </summary>
    public const double MaximumDim = 0.80;

    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static partial int GetWindowLong(IntPtr hWnd, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static partial int SetWindowLong(IntPtr hWnd, int index, int value);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private readonly Window _window;
    private bool _disposed;

    public string ScreenId { get; }

    public DimOverlay(ScreenInfo screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ScreenId = screen.Id;

        _window = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            Background = Brushes.Black,
            Opacity = 0,
            ShowInTaskbar = false,
            Topmost = true,
            ShowActivated = false,
            IsHitTestVisible = false,
            Focusable = false,
            Title = "Islet dimming",
        };

        _window.SourceInitialized += (_, _) => MakeClickThrough();
        _window.Show();
        Cover(screen);
    }

    /// <summary>
    /// Puts the sheet over a screen, in physical pixels. WPF would convert these
    /// using whichever monitor the window happens to be on, which is the wrong one
    /// by definition while it is being moved to another.
    /// </summary>
    public void Cover(ScreenInfo screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (_disposed) return;

        var handle = new WindowInteropHelper(_window).Handle;
        if (handle == IntPtr.Zero) return;

        // Bounds, not WorkArea: a sheet that stopped at the task bar would leave a
        // bright strip along the bottom of an otherwise dimmed screen.
        const uint SwpNoactivate = 0x0010;
        const uint SwpNozorder = 0x0004;
        var b = screen.Bounds;
        SetWindowPos(handle, IntPtr.Zero, b.Left, b.Top, b.Width, b.Height,
                     SwpNoactivate | SwpNozorder);
    }

    /// <summary>How dark, from 0 (off) to 1 — capped at <see cref="MaximumDim"/>.</summary>
    public void SetDim(double amount)
    {
        if (_disposed) return;

        var capped = Math.Clamp(amount, 0, MaximumDim);
        _window.Opacity = capped;

        // A sheet at zero is still a topmost layered window the compositor has to
        // deal with on every frame. Hide it rather than leave it there at nothing.
        if (capped <= 0.001 && _window.IsVisible) _window.Hide();
        else if (capped > 0.001 && !_window.IsVisible) _window.Show();
    }

    private void MakeClickThrough()
    {
        var handle = new WindowInteropHelper(_window).Handle;
        if (handle == IntPtr.Zero) return;

        var style = GetWindowLong(handle, GwlExStyle);
        SetWindowLong(handle, GwlExStyle, style | WsExTransparent | WsExToolWindow | WsExNoActivate);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // Leaving a black sheet behind would be the worst possible failure, so the
        // close is unconditional rather than conditional on anything.
        _window.Opacity = 0;
        _window.Close();
    }
}
