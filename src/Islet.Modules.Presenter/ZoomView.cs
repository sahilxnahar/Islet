// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Presenter;

/// <summary>One screen, larger, following the pointer.</summary>
internal interface IZoom : IDisposable
{
    View View { get; }

    ScreenRect Screen { get; }

    /// <summary>What it is, or is on its way to. One, and it is over.</summary>
    double Level { get; }

    /// <summary>Stands still while something is drawn.</summary>
    bool IsHeld { get; set; }

    void To(double level);

    event Action? Changed;

    /// <summary>It is back at its real size, and may be thrown away.</summary>
    event Action? Over;
}

/// <summary>
/// Zooms into a still picture of the screen, which Windows' own compositor scales.
///
/// Not the Magnification API, and that was measured (README.md). Its full-screen transform is as
/// smooth, and shows things that move. But what it does is not in Windows.Graphics.Capture, which
/// is what programs that share a screen use: the people watching would see no zoom at all. It also
/// acts on every screen at once and stops working when Windows' Magnifier runs. Two windows of
/// our own are seen by everybody, and Windows takes them away if this program dies.
///
/// The picture is shown once, at its real size, by a window underneath. The window on top shows
/// a part of that one through DwmRegisterThumbnail. So the graphics card does all the scaling
/// without its driver being loaded here, and a movement costs a tenth of a millisecond.
/// </summary>
internal sealed class ZoomView : IZoom
{
    internal const double Highest = 8;

    private static readonly TimeSpan Glide = TimeSpan.FromMilliseconds(180);

    private readonly Picture _picture;
    private readonly PlainWindow _under;
    private readonly PlainWindow _front;
    private readonly IntPtr _thumbnail;

    private (int X, int Y) _pointer;
    private double _shown = 1;
    private double _from = 1;
    private long _began;
    private bool _gliding;
    private bool _disposed;

    private ZoomView(ScreenRect screen, Picture picture, (int X, int Y) pointer)
    {
        Screen = screen;
        _picture = picture;
        _pointer = pointer;
        View = View.Whole(screen);

        _under = new PlainWindow(Tr("Islet: the screen as it was"), screen, NativeMethods.WsExTopmost) { Hears = PaintUnder };
        _front = new PlainWindow(Tr("Islet: zoom"), screen, NativeMethods.WsExTopmost) { Hears = Hear };
        _under.Show();
        NativeMethods.UpdateWindow(_under.Handle);
        Refused = NativeMethods.DwmRegisterThumbnail(_front.Handle, _under.Handle, out _thumbnail);
        Follow();
        if (Refused == 0) _front.Show();
    }

    /// <summary>Zero, unless Windows will not scale the one window in the other.</summary>
    private int Refused { get; }

    public View View { get; private set; }

    public ScreenRect Screen { get; }

    public double Level { get; private set; } = 1;

    public bool IsHeld { get; set; }

    public event Action? Changed;

    public event Action? Over;

    /// <summary>Clicking with the other button zooms back out.</summary>
    internal event Action? OutWanted;

    internal event Action<int>? Turned;

    internal IReadOnlyList<IntPtr> Handles => [_under.Handle, _front.Handle];

    /// <summary>The wheel has been turned that often. For whichever window is on top.</summary>
    internal static int Notches(IntPtr wParam) => (short)((long)wParam >> 16);

    internal static ZoomView? Open(ScreenRect screen, Picture picture, (int X, int Y) pointer)
    {
        var view = new ZoomView(screen, picture, pointer);
        if (view.Refused == 0) return view;

        Log.Write($"presenter: Windows would not scale the picture (0x{view.Refused:X8}), so there is no zoom");
        view.Dispose();
        return null;
    }

    public void To(double level)
    {
        Level = Math.Clamp(level, 1, Highest);
        _from = _shown;
        _began = Stopwatch.GetTimestamp();

        // For somebody who has switched movement off in Windows.
        if (SystemParameters.ClientAreaAnimation) Keep(true);
        else Reach(Level);
    }

    /// <summary>Once for each time the screen is drawn, and only while the size is changing.</summary>
    private void Keep(bool gliding)
    {
        if (gliding == _gliding) return;
        _gliding = gliding;
        if (gliding) CompositionTarget.Rendering += Step;
        else CompositionTarget.Rendering -= Step;
    }

    private void Step(object? sender, EventArgs e)
    {
        var gone = Stopwatch.GetElapsedTime(_began) / Glide;
        Reach(gone >= 1 ? Level : At(_from, Level, gone));
    }

    /// <summary>Quick at first and gentle at the end. By how many times and not by how much, which looks even.</summary>
    internal static double At(double from, double to, double along)
    {
        var left = 1 - Math.Clamp(along, 0, 1);
        return from * Math.Pow(to / from, 1 - (left * left * left));
    }

    private void Reach(double level)
    {
        _shown = level;
        Follow();
        if (level != Level) return;
        Keep(false);
        if (level <= 1) Over?.Invoke();
    }

    internal void PointTo(int x, int y)
    {
        if (IsHeld || _pointer == (x, y)) return;
        _pointer = (x, y);
        Follow();
    }

    private void Follow()
    {
        if (_disposed) return;
        View = View.Around(Screen, _pointer.X, _pointer.Y, _shown);
        var (source, destination) = View.ForThumbnail(Screen);
        var properties = new NativeMethods.ThumbnailProperties
        {
            Flags = 1 | 2 | 4 | 8 | 16,
            Source = source,
            Destination = destination,
            Opacity = 255,
            Visible = 1,
            ClientOnly = 1,
        };
        _ = NativeMethods.DwmUpdateThumbnailProperties(_thumbnail, in properties);
        Changed?.Invoke();
    }

    private IntPtr? Hear(int message, IntPtr wParam, IntPtr lParam)
    {
        switch (message)
        {
            case NativeMethods.WmMouseMove:
                PointTo(Screen.Left + (short)(long)lParam, Screen.Top + (short)((long)lParam >> 16));
                return IntPtr.Zero;

            case NativeMethods.WmMouseWheel:
                Turned?.Invoke(Notches(wParam));
                return IntPtr.Zero;

            case NativeMethods.WmRightUp:
                OutWanted?.Invoke();
                return IntPtr.Zero;

            default:
                return null;
        }
    }

    private IntPtr? PaintUnder(int message, IntPtr wParam, IntPtr lParam)
    {
        if (message == NativeMethods.WmEraseBackground) return new IntPtr(1);
        if (message != NativeMethods.WmPaint) return null;

        var dc = NativeMethods.BeginPaint(_under.Handle, out var paint);
        NativeMethods.BitBlt(dc, 0, 0, _picture.Width, _picture.Height, _picture.Dc, 0, 0, NativeMethods.SrcCopy);
        NativeMethods.EndPaint(_under.Handle, in paint);
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Keep(false);
        if (_thumbnail != IntPtr.Zero) _ = NativeMethods.DwmUnregisterThumbnail(_thumbnail);
        _front.Dispose();
        _under.Dispose();
        _picture.Dispose();
    }
}
