// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Presenter.Harness;

/// <summary>
/// The live half. Windows of its own, small, for a second or two. What needs the mouse or the
/// keyboard waits until nobody has touched them for a moment, and gives them back.
/// </summary>
internal static partial class Program
{
    private const string Usage = "pictures FOLDER | draw | zoom | dim | focus | touch | kill | idle | memory [PART]";

    private static int _wrong;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        // As in Islet.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        // Whatever happens, nothing of this is on a screen for longer than this.
        using var end = new Timer(_ => Environment.Exit(9), null, 55_000, Timeout.Infinite);
        switch (args)
        {
            case ["pictures", var folder]: Pictures(folder); break;
            case ["draw"]: Draw(); break;
            case ["zoom"]: Zoom(); break;
            case ["dim"]: Dim(); break;
            case ["focus"]: Focus(); break;
            case ["touch"]: Touch(); break;
            case ["kill"]: Kill(); break;
            case ["cover"]: Cover(); break;
            case ["idle"]: Idle(); break;
            case ["memory"]: Memory("all"); break;
            case ["memory", var part]: Memory(part); break;
            default:
                Console.WriteLine(Usage);
                return 2;
        }

        Console.WriteLine(_wrong == 0 ? "as it should be" : $"{_wrong} WRONG");
        return _wrong == 0 ? 0 : 1;
    }

    private static void See(string what, bool ok, string saw = "")
    {
        if (!ok) _wrong++;
        Console.WriteLine($"  {(ok ? "ok   " : "WRONG")}  {what}{(saw.Length > 0 ? $"  ({saw})" : "")}");
    }

    private static Application App(bool light = false)
    {
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Clear();
        LoadTheme(app, light);
        return app;
    }

    private static void Wait(double milliseconds)
    {
        var frame = new DispatcherFrame();
        _ = new DispatcherTimer(TimeSpan.FromMilliseconds(milliseconds), DispatcherPriority.Normal, (s, _) =>
        {
            ((DispatcherTimer)s!).Stop();
            frame.Continue = false;
        }, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
    }

    private static bool Until(Func<bool> done, double seconds = 3)
    {
        var began = Stopwatch.GetTimestamp();
        while (!done())
        {
            if (Stopwatch.GetElapsedTime(began).TotalSeconds > seconds) return false;
            Wait(5);
        }

        return true;
    }

    /// <summary>Nobody is using the computer at this moment. Gives up rather than interrupt.</summary>
    private static bool Quietly()
    {
        var began = Stopwatch.GetTimestamp();
        while (IdleFor() < 2500)
        {
            if (Stopwatch.GetElapsedTime(began).TotalSeconds > 40)
            {
                See("somebody is using the computer, so this was not tried", false);
                return false;
            }

            Thread.Sleep(100);
        }

        return true;
    }

    private static uint IdleFor()
    {
        var info = new LastInput { Size = 8 };
        return GetLastInputInfo(ref info) ? unchecked((uint)Environment.TickCount - info.Time) : 0;
    }

    /// <summary>A small part of the real screen that is taken for a whole one.</summary>
    private static ScreenInfo Small(int left = 200, int top = 160, int width = 480, int height = 320)
    {
        var real = Screens.Primary()!;
        var area = new ScreenRect(real.Bounds.Left + left, real.Bounds.Top + top, real.Bounds.Left + left + width, real.Bounds.Top + top + height);
        return new ScreenInfo
        {
            Id = "small", DeviceName = "small", Number = 9, IsPrimary = false, Scale = real.Scale, Bounds = area, WorkArea = area, Handle = real.Handle,
        };
    }

    /// <summary>The real Windows, but for the size of the screen.</summary>
    private sealed class SmallScenery(ScreenInfo screen) : IScenery
    {
        internal Scenery Real { get; } = new();

        internal MarksLayer? Layer { get; private set; }

        internal ZoomView? View { get; private set; }

        internal (int X, int Y)? At { get; set; }

        public IReadOnlyList<ScreenInfo> Screens() => [screen];

        public (int X, int Y) Pointer => At ?? (screen.Bounds.Left + (screen.Bounds.Width / 2), screen.Bounds.Top + (screen.Bounds.Height / 2));

        public void TakeEscape(Action pressed) => Real.TakeEscape(pressed);

        public void LeaveEscape() => Real.LeaveEscape();

        public IMarks Marks(IReadOnlyList<ScreenInfo> screens, Stage stage) => Layer = (MarksLayer)Real.Marks(screens, stage);

        public IZoom? Zoom(ScreenInfo of, (int X, int Y) pointer, Stage stage) => View = (ZoomView?)Real.Zoom(of, pointer, stage);

        public IDisposable? Dim(ScreenRect everything, double amount) => Real.Dim(everything, amount);

        public IPart? Rings(IReadOnlyList<ScreenInfo> screens, bool ring, bool clicks) => Real.Rings(screens, ring, clicks);

        public IPart? Keys() => Real.Keys();

        public IToolbar Toolbar(Stage stage) => Real.Toolbar(stage);
    }

    // ---- what is on the screen ----

    /// <summary>A few pixels of a window of our own, looked at and thrown away.</summary>
    private static (int R, int G, int B) Pixel(int x, int y)
    {
        using var picture = Picture.OfScreen(new ScreenRect(x, y, x + 1, y + 1))!;
        var value = Marshal.ReadInt32(picture.Bits);
        return ((value >> 16) & 255, (value >> 8) & 255, value & 255);
    }

    private static List<(IntPtr Handle, string Title, ScreenRect Bounds)> WindowsOf(int process)
    {
        var found = new List<(IntPtr, string, ScreenRect)>();
        WindowProc each = (window, extra) =>
        {
            _ = NativeMethods.GetWindowThreadProcessId(window, out var owner);
            if (owner != (uint)process || !NativeMethods.IsWindowVisible(window)) return true;
            var text = new char[128];
            var length = GetWindowText(window, text, text.Length);
            NativeMethods.GetWindowRect(window, out var r);
            found.Add((window, new string(text, 0, length), new ScreenRect(r.Left, r.Top, r.Right, r.Bottom)));
            return true;
        };
        EnumWindows(Marshal.GetFunctionPointerForDelegate(each), IntPtr.Zero);
        GC.KeepAlive(each);
        return found;
    }

    /// <summary>A plain window in a plain colour, to be drawn on, zoomed and dimmed.</summary>
    private static Window Plain(ScreenRect at, Brush fill, string title, UIElement? inside = null)
    {
        var window = new Window
        {
            Title = title, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Background = fill, Content = inside,
            ShowActivated = false, ShowInTaskbar = false, Left = at.Left, Top = at.Top, Width = 50, Height = 50,
        };
        window.SourceInitialized += (_, _) => NativeMethods.SetWindowPos(
            new WindowInteropHelper(window).Handle, IntPtr.Zero, at.Left, at.Top, at.Width, at.Height, NativeMethods.SwpNoActivate | NativeMethods.SwpNoZOrder);
        window.Show();
        return window;
    }

    private static string Spread(List<double> times)
    {
        times.Sort();
        return $"middle {times[times.Count / 2]:0.00} ms, 99 of 100 under {times[(int)(times.Count * 0.99)]:0.00} ms, worst {times[^1]:0.00} ms, {times.Count} times";
    }

    private static double Cpu() => Process.GetCurrentProcess().TotalProcessorTime.TotalMilliseconds;

    // ---- pictures ----

    private static void Pictures(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var light in new[] { false, true })
        {
            var app = App(light);
            var shade = light ? "light" : "dark";
            using var module = new PresenterModule();
            module.Start();
            Paint((FrameworkElement)module.CreateSettingsView(), 640, Path.Combine(folder, $"page-{shade}.png"));
            module.Stop();

            foreach (var tool in new[] { Tool.Mouse, Tool.Highlighter })
            {
                Stage? stage = null;
                stage = new Stage(new Nothing(), new PresenterOptions(), how => stage!.Apply(how(stage.Options)));
                stage.Use(tool);
                stage.Add(new Mark(Tool.Pen, [new Point(1, 1)], Colors.Red, 3));
                stage.Dim(true);
                Paint(new ToolbarView(stage), double.NaN, Path.Combine(folder, $"toolbar-{(tool == Tool.Mouse ? "mouse" : "drawing")}-{shade}.png"));
            }

            var label = new KeyLabel(() => null);
            var inside = (FrameworkElement)label.Content;
            label.Content = null;
            ((TextBlock)((Border)inside).Child).Text = "Ctrl + Shift + Escape";
            Paint(inside, double.NaN, Path.Combine(folder, $"keys-{shade}.png"));
            _ = app;
        }

        // As it is in earnest: on the thread of the tools, with the look of the app's own thread.
        var (live, _) = Small(Small());
        On(live, stage =>
        {
            stage.Use(Tool.Pen);
            var window = PresentationSource.CurrentSources.OfType<HwndSource>().Select(s => s.RootVisual).OfType<ToolbarWindow>().Single();
            window.UpdateLayout();
            var work = SystemParameters.WorkArea;
            See("the toolbar opens in the middle at the bottom", Math.Abs(window.Left + (window.ActualWidth / 2) - (work.Left + (work.Width / 2))) < 3 && window.Top + window.ActualHeight > work.Bottom - 60 && window.Top + window.ActualHeight <= work.Bottom);
            var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render((Visual)window.Content);
            Save(bitmap, Path.Combine(folder, "toolbar-on-its-thread.png"));
            GetWindowDisplayAffinity(Order.HandleOf(window), out var kept);
            See("the toolbar is left out of captures", kept == NativeMethods.AffinityLeftOut);
            var drawing = PresentationSource.CurrentSources.OfType<HwndSource>().Select(s => s.RootVisual).OfType<DrawWindow>().Single();
            GetWindowDisplayAffinity(Order.HandleOf(drawing), out kept);
            See("and the drawing is not", kept == 0);
            stage.Change(o => o with { ToolbarLeftOutOfCaptures = false });
        });
        Wait(100);
        On(live, _ =>
        {
            var window = PresentationSource.CurrentSources.OfType<HwndSource>().Select(s => s.RootVisual).OfType<ToolbarWindow>().Single();
            GetWindowDisplayAffinity(Order.HandleOf(window), out var kept);
            See("unless somebody wants it there", kept == 0);
        });
        live.Stop();

        Marks(Path.Combine(folder, "marks.png"));
        Rings(Path.Combine(folder, "rings.png"));
    }

    private static void Marks(string file)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 450, 420));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1D, 0x1C, 0x24)), null, new Rect(450, 0, 450, 420));
        }

        var wave = Enumerable.Range(0, 60).Select(i => new Point(60 + (i * 13), 60 + (25 * Math.Sin(i / 4.0)))).ToList();
        Mark[] marks =
        [
            new(Tool.Pen, wave, Colors.Red, 6),
            new(Tool.Highlighter, [new Point(60, 140), new Point(820, 150)], Color.FromRgb(0xFF, 0xC3, 0), 6),
            new(Tool.Arrow, [new Point(80, 300), new Point(300, 210)], Color.FromRgb(0x2F, 0x80, 0xED), 6),
            new(Tool.Arrow, [new Point(480, 300), new Point(700, 210)], Color.FromRgb(0x2F, 0x80, 0xED), 12),
            new(Tool.Box, [new Point(330, 200), new Point(570, 320)], Color.FromRgb(0x2B, 0xB6, 0x73), 6),
            new(Tool.Text, [new Point(60, 340)], Color.FromRgb(0x16, 0x15, 0x1B), 6, "Look here"),
            new(Tool.Text, [new Point(350, 340)], Colors.White, 6, "over the edge"),
            new(Tool.Text, [new Point(660, 340)], Color.FromRgb(0xE5, 0x38, 0x3B), 6, "यहाँ देखें"),
        ];
        var bitmap = new RenderTargetBitmap(900, 420, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        foreach (var mark in marks) bitmap.Render(Ink.Picture(mark));
        Save(bitmap, file);
    }

    private static void Rings(string file)
    {
        var target = new RenderTargetBitmap(900, 260, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 900, 130));
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 130, 900, 130));
            using var pictures = new PointerRings.Pictures(1.25);
            for (var row = 0; row < 2; row++)
            {
                var x = 10.0;
                foreach (var one in new[] { pictures.Ring, pictures.Pressed, pictures.Left[2], pictures.Left[6], pictures.Left[10], pictures.Right[2], pictures.Right[6] })
                {
                    var source = BitmapSource.Create(one.Width, one.Height, 96, 96, PixelFormats.Pbgra32, null, one.Bits, one.Width * one.Height * 4, one.Width * 4);
                    dc.DrawImage(source, new Rect(x, (row * 130) + ((130 - one.Height) / 2.0), one.Width, one.Height));
                    x += one.Width + 10;
                }
            }
        }

        target.Render(visual);
        Save(target, file);
    }

    /// <summary>Only ever a picture of a page of our own, drawn off the screen.</summary>
    private static void Paint(FrameworkElement view, double width, string file)
    {
        var frame = new Border { Child = view, Padding = new Thickness(16), Width = double.IsNaN(width) ? double.NaN : width + 32 };
        frame.SetResourceReference(Border.BackgroundProperty, "Bg");
        frame.Measure(new Size(double.IsNaN(width) ? 2000 : width + 32, double.PositiveInfinity));
        frame.Arrange(new Rect(frame.DesiredSize));
        frame.UpdateLayout();
        Wait(50);
        frame.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)frame.ActualWidth, (int)frame.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        Save(bitmap, file);
    }

    private static void Save(BitmapSource bitmap, string file)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
        Console.WriteLine($"  {file}");
    }

    private static void LoadTheme(Application app, bool light)
    {
        for (var at = new DirectoryInfo(AppContext.BaseDirectory); at is not null; at = at.Parent)
        {
            var folder = Path.Combine(at.FullName, "src", "Islet.App");
            if (!File.Exists(Path.Combine(folder, "Theme.xaml"))) continue;

            foreach (var name in new[] { light ? "Theme.Light.xaml" : "Theme.Dark.xaml", "Theme.xaml" })
            {
                using var stream = File.OpenRead(Path.Combine(folder, name));
                app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(stream));
            }

            return;
        }
    }

    /// <summary>A Windows with nothing in it, for a toolbar that is only drawn.</summary>
    private sealed class Nothing : IScenery, IMarks, IToolbar
    {
        public bool HasKeyboard => false;

        public (int X, int Y) Pointer => default;

        public IReadOnlyList<ScreenInfo> Screens() => [];

        public void TakeEscape(Action pressed) { }

        public void LeaveEscape() { }

        public IMarks Marks(IReadOnlyList<ScreenInfo> screens, Stage stage) => this;

        public IZoom? Zoom(ScreenInfo screen, (int X, int Y) pointer, Stage stage) => null;

        public IDisposable? Dim(ScreenRect everything, double amount) => this;

        public IPart? Rings(IReadOnlyList<ScreenInfo> screens, bool ring, bool clicks) => this;

        public IPart? Keys() => this;

        public IToolbar Toolbar(Stage stage) => this;

        public void Raise() { }

        public void Veil(bool on) { }

        public void Dispose() { }

        public void Use(Tool tool) { }

        public void See(ScreenRect screen, View view) { }

        public void Refresh() { }

        public void TakeKeyboard() { }

        public void ReturnKeyboard() { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput
    {
        public uint Size, Time;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool WindowProc(IntPtr window, IntPtr extra);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInput info);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumWindows(IntPtr each, IntPtr extra);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowDisplayAffinity(IntPtr window, out uint affinity);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetWindowText(IntPtr window, [Out] char[] text, int count);
}
