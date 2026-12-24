// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;
using Islet.Shared;
using Microsoft.Win32;

namespace Islet.Modules.Timers.Harness;

/// <summary>The parts only a real Windows can answer. Usage: alarm | notice | corner | quiet | idle | pictures FOLDER | island FOLDER | island-cost</summary>
internal static partial class Program
{
    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        switch (args.FirstOrDefault())
        {
            case "alarm": Alarm(); break;
            case "notice": Notice(); break;
            case "corner": Corner(); break;
            case "quiet": Console.WriteLine($"  in force: {Quiet.InForce()}, last chosen: {Quiet.Chosen()}, sound file there: {File.Exists(WindowsBell.SoundFile)}, PlaySoundW there: {NativeLibrary.TryGetExport(NativeLibrary.Load("winmm.dll"), "PlaySoundW", out _)}"); break;
            case "idle": Idle(); break;
            case "pictures" when args.Length > 1: Pictures(args[1]); break;
            case "island" when args.Length > 1: OnTheIsland(args[1]); break;
            case "island-cost": IslandCost(); break;
            default: Console.WriteLine("alarm | notice | corner | quiet | idle | pictures FOLDER | island FOLDER | island-cost"); return 2;
        }

        return _failed == 0 ? 0 : 1;
    }

    private static void Check(string what, bool ok, string? saw = null)
    {
        if (!ok) _failed++;
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}{(saw is null ? "" : $"  ({saw})")}");
    }

    private static TimerEngine Engine() => new(new WindowsClock(), new ClockAlarm(), new Book(), BookFile.Save);

    /// <summary>Windows' own timer, and Windows' own message that the clock was changed, sent to this process alone.</summary>
    private static void Alarm()
    {
        var engine = Engine();
        TimeSpan? late = null;
        engine.Rang += () => late = engine.Clock.Elapsed - engine.Book.Timers[^1].Ends!.At;

        engine.StartTimer(TimeSpan.FromSeconds(2));
        engine.StartTimer(TimeSpan.FromSeconds(3));
        Wait(2.5);
        Check("the first of two rang and the second has not", engine.Due.Count == 1);
        Wait(1);
        Check("then the second", engine.Due.Count == 2 && late is { TotalMilliseconds: < 200 }, $"{late?.TotalMilliseconds:0} ms late");

        var looked = 0;
        engine.Changed += () => looked++;
        SendMessage(OwnBroadcastWindow(), 0x001E, 0, IntPtr.Zero);
        Wait(0.5);
        Check("a change of the clock is noticed", looked == 1, $"{looked}");
        SendMessage(OwnBroadcastWindow(), 0x0218, 0x7, IntPtr.Zero);
        Wait(0.5);
        Check("and so is waking up", looked == 2, $"{looked}");
        engine.Dispose();
    }

    /// <summary>The real notice window, off the edge of the screen, and whether it takes the keyboard.</summary>
    private static void Notice()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadTheme(app, light: false);
        var before = GetForegroundWindow();
        var module = new TimersModule { Bell = new Silent() };
        module.Start();
        module.Engine!.StartTimer(TimeSpan.FromSeconds(1), "Harness");
        Wait(2);

        var window = app.Windows.OfType<DueNotice>().SingleOrDefault();
        Check("the notice came up", window is { IsVisible: true });
        var handle = new WindowInteropHelper(window!).Handle;
        Check("without taking the keyboard", GetForegroundWindow() != handle, $"the window in front {(GetForegroundWindow() == before ? "did not change" : "changed, and is not this one")}");
        Check("and is never on the taskbar or in Alt+Tab", (GetWindowLong(handle, -20) & 0x08000080) == 0x08000080);
        GetWindowRect(handle, out var r);
        var work = Screens.FromCursor()!.WorkArea;
        Check("in the bottom right corner", work.Right - r.Right is > 0 and < 60 && work.Bottom - r.Bottom is > 0 and < 60, $"{r.Left},{r.Top} to {r.Right},{r.Bottom} in {work}");
        module.AnswerAll();
        Wait(0.3);
        Check("answered, it is gone", !app.Windows.OfType<DueNotice>().Any());
        module.Stop();
    }

    private sealed class Silent : IBell
    {
        public bool IsQuiet => true;

        public void Ring(bool again)
        {
        }

        public void Stop()
        {
        }
    }

    /// <summary>
    /// What it costs to wait, against the same process before it waits for anything.
    /// Over twenty seconds first, which is how long .NET keeps a thread it has finished with.
    /// </summary>
    private static void Idle()
    {
        // Islet has this one already: it is the thread every module's Windows events come from.
        SystemEvents.UserPreferenceChanged += static (_, _) => { };
        Wait(22);
        var bare = Count();

        var module = new TimersModule();
        module.Start();
        Wait(8);
        var nothing = Count();

        module.Engine!.StartTimer(TimeSpan.FromHours(5));
        for (var n = 0; n < 20; n++)
        {
            module.Engine.Put(new Reminder { Text = "Reminder", Time = TimeOnly.FromDateTime(DateTime.Now.AddHours(3)), Days = [.. Enum.GetValues<DayOfWeek>()] });
        }

        Wait(22);
        var waiting = Count();
        Wait(10);
        var after = Count();
        Console.WriteLine($"  before:                    {bare}");
        Console.WriteLine($"  on, with nothing set:      {nothing}");
        Console.WriteLine($"  a timer and 20 reminders:  {waiting}");
        Console.WriteLine($"  10 seconds later:          {after}, {(after.Cpu - waiting.Cpu).TotalMilliseconds:0} ms of processor time (this loop's own included)");
        module.Stop();

        static Cost Count()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            using var me = Process.GetCurrentProcess();
            return new Cost(me.Threads.Count, me.PrivateMemorySize64 / 1048576.0, me.TotalProcessorTime);
        }
    }

    private readonly record struct Cost(int Threads, double PrivateMb, TimeSpan Cpu)
    {
        public override string ToString() => $"{Threads} threads, {PrivateMb:0.0} MB private";
    }

    private static void Pictures(string folder)
    {
        Directory.CreateDirectory(folder);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        foreach (var light in (bool[])[false, true])
        {
            app.Resources.MergedDictionaries.Clear();
            LoadTheme(app, light);
            var module = new TimersModule { Bell = new Silent(), ShowsNotice = false };
            module.Start();
            var engine = module.Engine!;
            engine.StartTimer(TimeSpan.FromMinutes(25));
            engine.Hold(engine.StartTimer(TimeSpan.FromMinutes(80), "Roast").Id);
            engine.ToggleStopwatch();
            Wait(1.3);
            engine.Lap();
            Wait(0.7);
            engine.Lap();
            engine.Put(new Reminder { Text = "Put the bins out", Time = new TimeOnly(19, 30), Days = [DayOfWeek.Thursday] });
            engine.Put(new Reminder { Text = "Ring the bank about the card, and ask whether the old one still works in the meantime", Time = new TimeOnly(9, 0), Date = DateOnly.FromDateTime(DateTime.Now.AddDays(3)) });
            engine.StartTimer(TimeSpan.FromSeconds(1), "Tea");
            Wait(1.5);

            var name = light ? "light" : "dark";
            Picture(new TimersView(module), 760, Path.Combine(folder, $"timers-{name}.png"));
            Picture(new TimersSettingsView(module), 760, Path.Combine(folder, $"timers-settings-{name}.png"));
            var notice = new DueNotice(module);
            notice.Refresh([.. engine.Due, new DueItem(Guid.NewGuid(), true, "Put the bins out", DateTime.UtcNow.AddMinutes(-140), TimeSpan.FromMinutes(140), 2)]);
            var content = (FrameworkElement)notice.Content;
            notice.Content = null;
            Picture(content, 380, Path.Combine(folder, $"timers-notice-{name}.png"));
            foreach (var timer in engine.Book.Timers.ToArray()) engine.Remove(timer.Id);
            module.Stop();
            File.Delete(BookFile.FilePath);
        }
    }

    /// <summary>Drawn in memory. Nothing appears on the screen.</summary>
    private static void Picture(FrameworkElement view, double width, string file)
    {
        var frame = new System.Windows.Controls.Border { Child = view, Padding = new Thickness(16), Width = width + 32 };
        frame.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "Bg");
        using var source = new HwndSource(new HwndSourceParameters("picture", (int)width + 32, 1400) { WindowStyle = unchecked((int)0x80000000), PositionX = -30000 })
        {
            RootVisual = frame,
        };
        frame.Measure(new Size(width + 32, 1600));
        frame.Arrange(new Rect(0, 0, width + 32, Math.Min(1600, frame.DesiredSize.Height)));
        Wait(0.4);
        var bitmap = new RenderTargetBitmap((int)frame.ActualWidth, (int)frame.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var to = File.Create(file);
        encoder.Save(to);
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

    /// <summary>Waits with the dispatcher running, which is where every event arrives.</summary>
    private static void Wait(double seconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(seconds), DispatcherPriority.Background,
            (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    /// <summary>The hidden window .NET hears Windows' messages on. This process's own, and no other.</summary>
    private static IntPtr OwnBroadcastWindow()
    {
        var found = IntPtr.Zero;
        EnumWindows((window, context) =>
        {
            _ = GetWindowThreadProcessId(window, out var owner);
            var name = new char[256];
            var length = GetClassName(window, name, name.Length);
            if (owner != Environment.ProcessId || !new string(name, 0, length).StartsWith(".NET-BroadcastEventWindow", StringComparison.Ordinal)) return true;
            found = window;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    private delegate bool WindowProc(IntPtr window, IntPtr context);

    [StructLayout(LayoutKind.Sequential)]
    private struct Edges
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(WindowProc proc, IntPtr context);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetClassName(IntPtr window, [Out] char[] name, int length);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr window, out int process);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong(IntPtr window, int index);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr window, out Edges rect);
}
