// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.EyeBreaks.Harness;

/// <summary>
/// The live half. The notice and the dimming for a second or two, what they cost, and pictures
/// drawn off the screen. The clock is a pretend one, so nobody waits twenty minutes.
/// </summary>
internal static partial class Program
{
    private const string Usage = "pictures FOLDER | show | kill | idle | memory";

    private static int _wrong;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        // As in Islet.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        // Whatever happens, nothing of this is on a screen for longer than this.
        using var end = new Timer(_ => Environment.Exit(9), null, args switch { ["cover"] => 4000, ["idle"] => 75_000, _ => 55_000 }, Timeout.Infinite);
        switch (args)
        {
            case ["pictures", var folder]: Pictures(folder); break;
            case ["show"]: Show(); break;
            case ["kill"]: Kill(); break;
            case ["cover"]: Cover(); break;
            case ["idle"]: Idle(); break;
            case ["memory"]: Memory(); break;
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

    private sealed class PretendWorld : IWorld
    {
        public TimeSpan Clock { get; set; } = TimeSpan.FromDays(1);

        public TimeSpan Idle => TimeSpan.Zero;

        public bool IsLocked => false;

        /// <summary>The real answer, so that a break that hides itself by looking like a film is noticed.</summary>
        public Hold Busy(bool quietToo) => Real ? new WindowsWorld().Busy(quietToo) : Hold.None;

        internal bool Real { get; init; }
    }

    private static void App(bool light = false)
    {
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Clear();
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

    // ---- pictures ----

    private static void Pictures(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var light in new[] { false, true })
        {
            App(light);
            var shade = light ? "light" : "dark";
            var world = new PretendWorld();
            using var module = new EyeBreaksModule { OpenWorld = () => world };
            module.Change(new EyeBreakOptions { LongBreaks = light });
            module.Start();
            Paint((FrameworkElement)module.CreateSettingsView(), 640, Path.Combine(folder, $"eye-page-{shade}.png"));
            module.Stop();

            // The windows themselves, never shown.
            var both = new StackPanel { Margin = new Thickness(16) };
            foreach (var isLong in new[] { false, true })
            {
                var notice = new BreakNotice(isLong, () => { }, () => { });
                notice.Say(isLong ? TimeSpan.FromSeconds(287) : TimeSpan.FromSeconds(17));
                var inside = (FrameworkElement)notice.Content;
                notice.Content = null;
                inside.Margin = new Thickness(0, 0, 0, 16);
                both.Children.Add(inside);
                notice.Close();
            }

            Paint(both, 372, Path.Combine(folder, $"eye-notice-{shade}.png"));
        }
    }

    private static void Paint(FrameworkElement view, double width, string file)
    {
        var frame = new Border { Child = view, Padding = new Thickness(16), Width = width + 32 };
        frame.SetResourceReference(Border.BackgroundProperty, "Bg");
        frame.Measure(new Size(width + 32, double.PositiveInfinity));
        frame.Arrange(new Rect(frame.DesiredSize));
        frame.UpdateLayout();
        Wait(50);
        frame.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)frame.ActualWidth, (int)frame.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
        Console.WriteLine($"  {file}");
    }

    // ---- on the real screen, for under two seconds ----

    private static List<(IntPtr Handle, ScreenRect Bounds, string Class)> WindowsOf(int process)
    {
        var found = new List<(IntPtr, ScreenRect, string)>();
        WindowProc each = (window, extra) =>
        {
            _ = GetWindowThreadProcessId(window, out var owner);
            if (owner != (uint)process || !IsWindowVisible(window)) return true;
            GetWindowRect(window, out var r);
            var name = new char[128];
            found.Add((window, new ScreenRect(r.Left, r.Top, r.Right, r.Bottom), new string(name, 0, GetClassName(window, name, name.Length))));
            return true;
        };
        EnumWindows(Marshal.GetFunctionPointerForDelegate(each), IntPtr.Zero);
        GC.KeepAlive(each);
        return found;
    }

    private static void Show()
    {
        App();
        var world = new PretendWorld { Real = true };
        See("nothing holds a break back at this moment, so this can be tried", world.Busy(true) == Hold.None, world.Busy(true).ToString());
        using var module = new EyeBreaksModule { OpenWorld = () => world };
        module.Change(new EyeBreakOptions { Way = Way.Dim });
        module.Start();
        var front = GetForegroundWindow();
        var taskbar = FindWindow("Shell_TrayWnd", null);
        See("nothing is on the screen before", WindowsOf(Environment.ProcessId).Count == 0);

        // As it comes by itself, twenty minutes later.
        for (var i = 0; i < 80 && module.Engine!.Phase == Phase.Counting; i++)
        {
            world.Clock += TimeSpan.FromSeconds(15);
            module.Engine.Tick();
        }

        var came = module.Engine!.Phase == Phase.Break;
        Wait(700);
        var windows = WindowsOf(Environment.ProcessId);
        var sheet = windows.FirstOrDefault(w => w.Class == "Static");
        var notice = windows.FirstOrDefault(w => w.Class != "Static");
        See("a break comes: a sheet and a notice", came && windows.Count == 2, string.Join(", ", windows.Select(w => $"{w.Class} {w.Bounds}")));
        See("the sheet covers the screens and the notice is on top of it",
            sheet.Bounds == SoftSheet.Everything(Screens.All()) && windows[0].Handle == notice.Handle);
        GetLayeredWindowAttributes(sheet.Handle, out var key, out var alpha, out var flags);
        See("it gets darker softly", alpha is > 20 and < 115, $"{alpha} of 255 after 0.7 s");
        var middle = ((sheet.Bounds.Left + sheet.Bounds.Right) / 2, (sheet.Bounds.Top + sheet.Bounds.Bottom) / 2);
        var hit = WindowFromPoint(((long)(uint)middle.Item2 << 32) | (uint)middle.Item1);
        See("a click in the middle goes to what is underneath", hit != sheet.Handle && hit != IntPtr.Zero);
        var button = WindowFromPoint(((long)(uint)(notice.Bounds.Top + 30) << 32) | (uint)(notice.Bounds.Left + 30));
        See("and one on the notice to the notice", button == notice.Handle);
        See("the keyboard is where it was", GetForegroundWindow() == front);
        See("the taskbar is still on top of windows", (GetWindowLong(taskbar, -20) & 8) != 0);
        world.Clock += TimeSpan.FromSeconds(4);
        module.Engine.Tick();
        See("the dimming is not taken for a film", module.Engine.Phase == Phase.Break, $"{module.Engine.Hold}");

        // Not with the mouse, which somebody may be using: what its click would do.
        var window = Application.Current.Windows.OfType<BreakNotice>().Single();
        Press(window, 1);
        Wait(50);
        See("In five minutes takes all of it away", module.Engine.Phase == Phase.Later && WindowsOf(Environment.ProcessId).Count == 0);
        See("and the keyboard is still where it was", GetForegroundWindow() == front);
        module.Stop();
    }

    private static void Press(BreakNotice window, int which)
    {
        var answers = (WrapPanel)((StackPanel)((Border)window.Content).Child).Children[^1];
        answers.Children[which].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    /// <summary>The child of the next one. Its own timer ends it after four seconds.</summary>
    private static void Cover()
    {
        App();
        var world = new PretendWorld();
        var module = new EyeBreaksModule { OpenWorld = () => world };
        module.Change(new EyeBreakOptions { Way = Way.Dim });
        module.Start();
        module.Engine!.Now();
        Wait(200);
        Console.WriteLine("covered");
        Wait(10_000);
    }

    private static void Kill()
    {
        using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "cover") { RedirectStandardOutput = true, UseShellExecute = false })!;
        See("a child has dimmed the screens", child.StandardOutput.ReadLine() == "covered" && WindowsOf(child.Id).Count == 2, $"{WindowsOf(child.Id).Count} windows");
        var began = Stopwatch.GetTimestamp();
        child.Kill();
        while (WindowsOf(child.Id).Count > 0 && Stopwatch.GetElapsedTime(began).TotalSeconds < 5) Thread.Sleep(1);
        See("killed, and nothing of it is left", WindowsOf(child.Id).Count == 0, $"{Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms");
        child.WaitForExit(3000);
    }

    // ---- what it costs ----

    private static double Cpu() => Process.GetCurrentProcess().TotalProcessorTime.TotalMilliseconds;

    private static void Idle()
    {
        App();
        Report("before");
        using var module = new EyeBreaksModule();
        Measure("switched off", 4);
        module.Start();
        Report("switched on");

        // The first tick loads code, once.
        Wait(16_000);
        Measure("switched on, with the real clock, for two ticks", 31);

        // The timer comes too seldom to measure, so what it does is done many times over.
        var world = new WindowsWorld();
        Each("one tick, four a minute", 20_000, () =>
        {
            _ = world.Clock;
            _ = world.Idle;
            _ = world.IsLocked;
        });
        Each("whether something is going on, only when a break is due", 300, () => _ = world.Busy(true));
        Each("the same while nobody is there, four a minute", 300, () => _ = world.Busy(false));
        Each("  of that: what Windows calls the state of the shell", 300, () => _ = WindowsWorld.ShellState());
        Each("  the window in front", 300, () => _ = WindowsWorld.FullScreenInFront());
        Each("  whether the screen is held on", 300, () => _ = WindowsWorld.HeldOn());
        Each("  the microphone, by Windows' list", 300, () => _ = WindowsWorld.MicrophoneInUse());
        Each("  the microphone, by the sound system", 100, () => _ = Islet.Shared.Calls.IsOn("", _ => null));
        Each("  Do Not Disturb", 300, () => _ = Quiet.IsOn());
        module.Stop();
        See("switched off again there is no timer", module.TimerInterval is null);
    }

    private static void Each(string what, int times, Action one)
    {
        one();
        var began = Stopwatch.GetTimestamp();
        for (var i = 0; i < times; i++) one();
        Console.WriteLine($"  {what}: {Stopwatch.GetElapsedTime(began).TotalMicroseconds / times:0.0} µs");
    }

    private static void Measure(string what, int seconds)
    {
        Wait(1000);
        var before = Cpu();
        Wait(seconds * 1000);
        Console.WriteLine($"  {what}: {Cpu() - before:0} ms of processor in {seconds} s");
    }

    private static void Memory()
    {
        App();
        Report("before");
        var world = new PretendWorld();
        using var module = new EyeBreaksModule { OpenWorld = () => world };
        module.Change(new EyeBreakOptions { Way = Way.Dim });
        module.Start();
        for (var i = 1; i <= 30; i++)
        {
            // Each is there for a moment, and never as dark as it would get.
            module.Engine!.Now();
            Wait(60);
            if (i == 1) Report("with a break on");
            module.Engine.Skip();
            Wait(20);
            if (i is 1 or 10 or 20 or 30) Report($"after {i}");
        }

        module.Stop();
        See("no window is left", WindowsOf(Environment.ProcessId).Count == 0);
    }

    private static void Report(string when)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var me = Process.GetCurrentProcess();
        Console.WriteLine($"  {when}: {me.PrivateMemorySize64 / 1048576.0:0.0} MB private, {GC.GetTotalMemory(false) / 1048576.0:0.00} MB of it objects, " +
            $"{me.HandleCount} handles, {GetGuiResources(me.Handle, 0)} GDI, {GetGuiResources(me.Handle, 1)} USER, {me.Threads.Count} threads");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Edges
    {
        public int Left, Top, Right, Bottom;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool WindowProc(IntPtr window, IntPtr extra);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumWindows(IntPtr each, IntPtr extra);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr window, out Edges rect);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetClassName(IntPtr window, [Out] char[] name, int length);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLayeredWindowAttributes(IntPtr window, out uint key, out byte alpha, out uint flags);

    [LibraryImport("user32.dll")]
    private static partial IntPtr WindowFromPoint(long point);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindow(string name, string? title);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong(IntPtr window, int index);

    [LibraryImport("user32.dll")]
    private static partial uint GetGuiResources(IntPtr process, uint kind);
}
