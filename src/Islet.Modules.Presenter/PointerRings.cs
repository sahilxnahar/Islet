// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Core;

namespace Islet.Modules.Presenter;

/// <summary>
/// A ring that goes with the pointer, and one that spreads from every click.
///
/// It follows the mouse with a hook on a thread of its own, there only while the rings are on.
/// Raw input would do without a hook, but Windows has one listener for that in each program, and
/// in Islet it is the Mouse and keyboard module's. The hook notes where the mouse is and lets go
/// at once, so nothing here, drawing included, can hold the mouse up.
/// </summary>
internal sealed class PointerRings : IPart
{
    internal const double Diameter = 60;

    private const int Moved = NativeMethods.WmApp + 1;
    private const int Leave = NativeMethods.WmApp + 2;
    private const int Pulses = 12;
    private const uint PulseEvery = 25;

    private readonly bool _ring;
    private readonly bool _clicks;
    private readonly IReadOnlyList<(ScreenRect Bounds, double Scale)> _screens;
    private readonly Dictionary<double, Pictures> _pictures = [];
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private readonly Lock _gate = new();

    private NativeMethods.HookProc? _onMouse;
    private Sprite? _pointer;
    private Sprite? _pulse;
    private IntPtr _listener;

    // Between the hook and the messages, which are on the same thread.
    private (int X, int Y) _at;
    private bool _told;
    private bool _pressed;
    private (int X, int Y, bool Right)? _click;
    private int _step;
    private volatile bool _veiled;

    internal PointerRings(IReadOnlyList<ScreenInfo> screens, bool ring, bool clicks)
    {
        _ring = ring;
        _clicks = clicks;
        _screens = [.. screens.Select(s => (s.Bounds, s.Scale))];

        // Here, where there is a WPF to draw with.
        foreach (var scale in _screens.Select(s => s.Scale).Distinct()) _pictures[scale] = new Pictures(scale);

        // Not translated: only a debugger shows the name of a thread.
        _thread = new Thread(Run) { IsBackground = true, Name = "Islet pointer rings" };
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(2));
    }

    /// <summary>False when Windows would not say where the mouse is.</summary>
    internal bool IsWorking { get; private set; }

    /// <summary>Where the ring is, for the harness.</summary>
    internal IntPtr RingHandle => _pointer?.Handle ?? IntPtr.Zero;

    private void Run()
    {
        var hook = IntPtr.Zero;
        try
        {
            const int mouse = 14;
            _onMouse = OnMouse;
            _pointer = new Sprite(Tr("Islet: ring round the pointer")) { Hears = Hear };
            _pulse = new Sprite(Tr("Islet: ring on a click"));
            _listener = _pointer.Handle;
            hook = NativeMethods.SetWindowsHook(mouse, Marshal.GetFunctionPointerForDelegate(_onMouse), NativeMethods.GetModuleHandle(IntPtr.Zero), 0);
            IsWorking = hook != IntPtr.Zero;
            if (!IsWorking) Log.Write($"presenter: Windows would not say where the mouse is (error {Marshal.GetLastPInvokeError()})");
            if (NativeMethods.GetCursorPos(out var now)) _at = (now.X, now.Y);
            _ready.Set();
            if (!IsWorking) return;

            Follow();
            while (NativeMethods.GetMessage(out var message, IntPtr.Zero, 0, 0) > 0) _ = NativeMethods.DispatchMessage(in message);
        }
        catch (Exception ex)
        {
            // Nobody else would catch it on this thread, and it would end all of Islet.
            Log.Write($"presenter: the rings stopped ({ex.GetType().Name}: {ex.Message})");
            IsWorking = false;
        }
        finally
        {
            if (hook != IntPtr.Zero) NativeMethods.UnhookWindowsHookEx(hook);
            _pointer?.Dispose();
            _pulse?.Dispose();
            _ready.Set();
        }
    }

    private IntPtr OnMouse(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            _at = (Marshal.ReadInt32(lParam), Marshal.ReadInt32(lParam, 4));
            var what = (int)wParam.ToInt64();
            switch (what)
            {
                case NativeMethods.WmLeftDown or NativeMethods.WmRightDown or NativeMethods.WmMiddleDown:
                    _pressed = true;
                    _click = (_at.X, _at.Y, what == NativeMethods.WmRightDown);
                    break;
                case NativeMethods.WmLeftUp or NativeMethods.WmRightUp or NativeMethods.WmMiddleUp:
                    _pressed = false;
                    break;
            }

            // One message for however many movements come before it is read.
            if (!_told) _told = NativeMethods.PostMessage(_listener, Moved, IntPtr.Zero, IntPtr.Zero);
        }

        return NativeMethods.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private IntPtr? Hear(int message, IntPtr wParam, IntPtr lParam)
    {
        switch (message)
        {
            case Moved:
                _told = false;
                Follow();
                if (_click is { } click)
                {
                    _click = null;
                    if (_clicks) Pulse(click);
                }

                return IntPtr.Zero;

            case NativeMethods.WmTimer:
                StepPulse();
                return IntPtr.Zero;

            case Leave:
                NativeMethods.PostQuitMessage(0);
                return IntPtr.Zero;

            default:
                return null;
        }
    }

    private Pictures For(int x, int y)
    {
        foreach (var (bounds, scale) in _screens)
        {
            if (bounds.Contains(x, y)) return _pictures[scale];
        }

        return _pictures.Values.First();
    }

    private void Follow()
    {
        if (!_ring || _veiled) return;

        // A film or a finger hides the pointer, and a ring round nothing would be left behind.
        var cursor = new NativeMethods.CursorInfo { Size = Marshal.SizeOf<NativeMethods.CursorInfo>() };
        if (NativeMethods.GetCursorInfo(ref cursor) && cursor.Flags != 1)
        {
            _pointer!.Hide();
            return;
        }

        var pictures = For(_at.X, _at.Y);
        _pointer!.Put(_pressed ? pictures.Pressed : pictures.Ring, _at.X, _at.Y);
    }

    private (int X, int Y, bool Right) _pulseAt;

    private void Pulse((int X, int Y, bool Right) click)
    {
        _pulseAt = click;
        _step = 0;
        StepPulse();
        NativeMethods.SetTimer(_listener, 1, PulseEvery, IntPtr.Zero);
    }

    private void StepPulse()
    {
        if (_step >= Pulses)
        {
            NativeMethods.KillTimer(_listener, 1);
            _pulse!.Hide();
            return;
        }

        var pictures = For(_pulseAt.X, _pulseAt.Y);
        _pulse!.Put((_pulseAt.Right ? pictures.Right : pictures.Left)[_step++], _pulseAt.X, _pulseAt.Y);
    }

    /// <summary>It sees to that itself, whenever the mouse moves.</summary>
    public void Raise()
    {
    }

    public void Veil(bool on)
    {
        _veiled = on;
        if (on)
        {
            _pointer?.Hide();
            _pulse?.Hide();
        }
        else
        {
            NativeMethods.PostMessage(_listener, Moved, IntPtr.Zero, IntPtr.Zero);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_thread.IsAlive) NativeMethods.PostMessage(_listener, Leave, IntPtr.Zero, IntPtr.Zero);
        }

        _thread.Join(TimeSpan.FromSeconds(2));
        foreach (var one in _pictures.Values) one.Dispose();
        _pictures.Clear();
        _ready.Dispose();
    }

    /// <summary>A small see-through picture that clicks go through.</summary>
    private sealed class Sprite(string title) : PlainWindow(
        title, new ScreenRect(-200, -200, -199, -199),
        NativeMethods.WsExTopmost | NativeMethods.WsExLayered | NativeMethods.WsExTransparent)
    {
        private Picture? _shown;

        internal void Put(Picture picture, int x, int y)
        {
            var (left, top) = (x - (picture.Width / 2), y - (picture.Height / 2));

            // Its picture once, and after that only its place. Always on top again, because a
            // menu that opened since is over it.
            if (_shown != picture)
            {
                var to = new NativeMethods.Point { X = left, Y = top };
                var size = new NativeMethods.Size { Width = picture.Width, Height = picture.Height };
                var blend = new NativeMethods.Blend { Alpha = 255, Format = 1 };
                NativeMethods.UpdateLayeredWindow(Handle, IntPtr.Zero, in to, in size, picture.Dc, default, 0, in blend, 2);
                _shown = picture;
            }

            NativeMethods.SetWindowPos(
                Handle, NativeMethods.Topmost, left, top, 0, 0,
                NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate | NativeMethods.SwpShow);
        }
    }

    /// <summary>Everything the rings look like at one scale, drawn once.</summary>
    internal sealed class Pictures : IDisposable
    {
        private static readonly Color Yellow = Color.FromRgb(0xFF, 0xD5, 0x3D);
        private static readonly Color Blue = Color.FromRgb(0x4F, 0xB6, 0xFF);

        internal Pictures(double scale)
        {
            Ring = Draw(scale, Diameter, 3, Yellow, 0.95, 0.10);
            Pressed = Draw(scale, Diameter * 0.8, 4, Yellow, 1, 0.32);
            Left = [.. Enumerable.Range(0, Pulses).Select(step => Spread(scale, step, Yellow))];
            Right = [.. Enumerable.Range(0, Pulses).Select(step => Spread(scale, step, Blue))];
        }

        internal Picture Ring { get; }

        internal Picture Pressed { get; }

        internal Picture[] Left { get; }

        internal Picture[] Right { get; }

        private static Picture Spread(double scale, int step, Color colour)
        {
            var along = step / (double)Pulses;
            return Draw(scale, 24 + (76 * along), 4, colour, 1 - (along * along), 0);
        }

        /// <summary>A thin dark edge on both sides, so that it is seen on white as well.</summary>
        private static Picture Draw(double scale, double diameter, double thick, Color colour, double line, double inside)
        {
            var side = (int)Math.Ceiling((diameter + 4) * scale);
            var middle = new Point(side / 2.0, side / 2.0);
            var radius = (diameter - thick) / 2 * scale;

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawEllipse(null, new Pen(Shade(Colors.Black, line * 0.45), (thick + 2) * scale), middle, radius, radius);
                dc.DrawEllipse(Shade(colour, inside), new Pen(Shade(colour, line), thick * scale), middle, radius, radius);
            }

            var target = new RenderTargetBitmap(side, side, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            var pixels = new byte[side * side * 4];
            target.CopyPixels(pixels, side * 4, 0);
            return Picture.Of(pixels, side, side);
        }

        private static SolidColorBrush Shade(Color colour, double opacity) => new(colour) { Opacity = opacity };

        public void Dispose()
        {
            Ring.Dispose();
            Pressed.Dispose();
            foreach (var one in Left.Concat(Right)) one.Dispose();
        }
    }
}
