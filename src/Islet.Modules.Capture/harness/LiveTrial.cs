// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Capture.Harness;

/// <summary>
/// The parts that need a real screen. Every rectangle copied is one that a window opened
/// here covers completely, and nothing is written anywhere.
/// </summary>
internal static partial class LiveTrial
{
    private const int Width = 400;
    private const int Height = 300;

    private static int _failed;

    internal static int Run()
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var main = Core.Screens.All().First(s => s.Bounds.Contains(0, 0));
        var work = main.WorkArea;
        var place = new ScreenRect(work.Right - Width - 40, work.Bottom - Height - 40, work.Right - 40, work.Bottom - 40);
        Console.WriteLine($"The screen is {main.Bounds.Width} x {main.Bounds.Height} at {main.Scale:0.##}. Using {Width} x {Height} of it.");

        var pattern = Drawn.Pattern(Width, Height);
        var under = Show(pattern, place, "Islet capture trial, under");
        Drawn.Wait(400);
        Check("a window is copied exactly, pixel for pixel", Same(Copy(place), pattern, new ScreenRect(0, 0, Width, Height)));

        var found = WindowBoxes.Read().FirstOrDefault(w => w.Handle == Handle(under));
        Check("it is found, at its real edges", found is { Protection: Protection.None } && found.Bounds == place);

        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 20; i++) Copy(place);
        Console.WriteLine($"        copying it took {watch.Elapsed.TotalMilliseconds / 20:0.0} ms");

        Protected(place, pattern);
        Overlay(place, pattern, main.Scale);

        under.Close();
        Console.WriteLine(_failed == 0 ? "All right." : $"{_failed} FAILED.");
        return _failed;
    }

    private static void Protected(ScreenRect place, Pixels pattern)
    {
        var inner = new ScreenRect(place.Left + 50, place.Top + 50, place.Left + 250, place.Top + 150);
        var window = Show(Drawn.Pattern(200, 100), inner, "Islet capture trial, protected");
        var handle = Handle(window);

        Check("Windows agrees to protect a window", SetWindowDisplayAffinity(handle, 1));
        Drawn.Wait(300);
        var copy = Copy(place);
        Check("one that forbids pictures is black in the copy", Every(copy, new ScreenRect(50, 50, 250, 150), (_, _) => Rgb.Black));
        var windows = WindowBoxes.Read().Where(w => w.Handle == handle || w.Bounds == place).ToList();
        Check("and is warned about", WindowBoxes.Warning(windows, place)?.Contains("black", StringComparison.Ordinal) == true);

        Check("Windows agrees to leave it out", SetWindowDisplayAffinity(handle, 0x11));
        Drawn.Wait(300);
        copy = Copy(place);
        Check("one that asks to be left out is black as well", Every(copy, new ScreenRect(50, 50, 250, 150), (_, _) => Rgb.Black));
        windows = WindowBoxes.Read().Where(w => w.Handle == handle).ToList();
        Check("and is warned about too", WindowBoxes.Warning(windows, place) is not null);
        window.Close();
        Drawn.Wait(200);
    }

    private static void Overlay(ScreenRect place, Pixels pattern, double scale)
    {
        var before = GetForegroundWindow();
        var capturer = new Capturer(new CaptureOptions()) { PickFolder = _ => null };
        var session = new CaptureSession(
            Drawn.Invented(place, scale, pattern.ToBitmap()), [], CaptureTool.Screenshot, CaptureAim.Area, place.Left + 5, place.Top + 5);
        capturer.Open(session, takeKeyboard: false);
        Drawn.Wait(400);

        var window = capturer.Windows[0];
        GetWindowRect(Handle(window), out var rect);
        Check("the overlay is exactly over its screen", rect.Left == place.Left && rect.Top == place.Top && rect.Right == place.Right && rect.Bottom == place.Bottom);
        Check("and took no keyboard", GetForegroundWindow() == before || GetForegroundWindow() != Handle(window));

        // Everything from 150 down, so the instructions at the top are not in the way.
        session.PointerDown(place.Left + 20, place.Top + 150, 8);
        session.PointerMoved(place.Left + 379, place.Top + 279);
        Drawn.Wait(300);
        var copy = Copy(place);
        Check("inside the area the frozen picture is shown pixel for pixel", Same(copy, pattern, new ScreenRect(40, 190, 360, 270)));
        Check("outside it is dimmed", Every(copy, new ScreenRect(2, 200, 15, 270), (x, y) => Dimmed(pattern.At(x, y)), 2));
        Check("the area is as many pixels as were dragged", session.Area is { Width: 360, Height: 130 });

        session.PointerUp(place.Left + 379, place.Top + 279);
        Drawn.Wait(200);
        Check("then the bar appears", window.Bar is not null);
        capturer.Leave();
        Drawn.Wait(200);
        Check("leaving takes it away", !capturer.IsOpen && Same(Copy(place), pattern, new ScreenRect(0, 0, Width, Height)));
    }

    private static Rgb Dimmed(Rgb c) => new(Dim(c.R), Dim(c.G), Dim(c.B));

    private static byte Dim(byte v) => (byte)Math.Round(v * (255 - 0x73) / 255.0);

    internal static Window Show(Pixels picture, ScreenRect place, string title, bool through = false)
    {
        var image = new Image { Source = picture.ToBitmap(), Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        var window = new Window
        {
            Title = title, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Topmost = true,
            ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Content = image,
            AllowsTransparency = through,
        };
        window.SourceInitialized += (_, _) =>
        {
            Put(window, place);
            if (through) _ = NativeMethods.SetWindowLong(Handle(window), -20, NativeMethods.WsExTransparent | NativeMethods.WsExNoActivate | 0x80000);
        };
        window.Show();
        Put(window, place);
        return window;
    }

    private static void Put(Window window, ScreenRect place) =>
        SetWindowPos(Handle(window), -1, place.Left, place.Top, place.Width, place.Height, 0x0010);

    internal static IntPtr Handle(Window window) => new WindowInteropHelper(window).Handle;

    private static Pixels Copy(ScreenRect place) => Pixels.From(ScreenGrab.Copy(place) ?? throw new InvalidOperationException("no picture"));

    private static bool Same(Pixels copy, Pixels wanted, ScreenRect area) => Every(copy, area, wanted.At);

    private static bool Every(Pixels copy, ScreenRect area, Func<int, int, Rgb> wanted, int slack = 0)
    {
        var wrong = 0;
        for (var y = area.Top; y < area.Bottom; y++)
        {
            for (var x = area.Left; x < area.Right; x++)
            {
                var (is_, should) = (copy.At(x, y), wanted(x, y));
                if (Math.Abs(is_.R - should.R) > slack || Math.Abs(is_.G - should.G) > slack || Math.Abs(is_.B - should.B) > slack) wrong++;
            }
        }

        if (wrong > 0) Console.WriteLine($"        {wrong} of {area.Width * area.Height} pixels differ");
        return wrong == 0;
    }

    private static void Check(string what, bool ok)
    {
        if (!ok) _failed++;
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Box
    {
        public int Left, Top, Right, Bottom;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowDisplayAffinity(IntPtr window, uint affinity);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr window, out Box rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
