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
using Islet.Modules.Usage.Tests;
using Microsoft.Win32;

namespace Islet.Modules.Usage.Harness;

/// <summary>The parts only a real Windows can answer. Usage: windows | listen SECONDS | front | notice | idle | pictures FOLDER</summary>
internal static partial class Program
{
    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        switch (args.FirstOrDefault())
        {
            case "windows": Windows(); break;
            case "listen": Listen(args.Length > 1 ? int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 40); break;
            case "front": Front(); break;
            case "notice": Notice(); break;
            case "idle": Idle(); break;
            case "pictures" when args.Length > 1: Pictures(args[1]); break;
            default: Console.WriteLine("windows | listen SECONDS | front | notice | idle | pictures FOLDER"); return 2;
        }

        return _failed == 0 ? 0 : 1;
    }

    private static void Check(string what, bool ok, string? saw = null)
    {
        if (!ok) _failed++;
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}{(saw is null ? "" : $"  ({saw})")}");
    }

    /// <summary>Whether every window that is open can be put down to a program. How many, not which.</summary>
    private static void Windows()
    {
        using var desk = new WindowsDesk();
        int all = 0, known = 0, early = 0;
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || GetWindowTextLength(window) == 0) return true;
            all++;
            if (desk.Of(window, out var frame) is { Key.Length: > 0, Name.Length: > 0 }) known++;
            if (frame) early++;
            return true;
        }, IntPtr.Zero);
        Console.WriteLine($"  {all} windows: {known} put down to a program, {early} frames of Store apps that are not running, {all - known - early} the desktop or parts of Windows");
        Console.WriteLine($"  the one in front is {(desk.Front() is null ? "none that is counted" : "known")}");
        Check("the window titles are read by nobody", !typeof(WindowsDesk).GetMethods(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).Any(m => m.Name.Contains("WindowText", StringComparison.Ordinal)));
    }

    /// <summary>Windows' real events. The ones about locking and sleep are sent to this process alone.</summary>
    private static void Listen(int seconds)
    {
        using var desk = new WindowsDesk();
        var heard = new List<string>();
        desk.Absent += (what, began, _) => heard.Add($"{what} {began}");
        desk.ClockChanged += () => heard.Add("clock");
        var own = OwnBroadcastWindow();

        foreach (var (message, value, says) in ((uint, int, string)[])
                 [(0x02B1, 7, "Locked True"), (0x02B1, 8, "Locked False"), (0x0218, 4, "Asleep True"), (0x0218, 7, "Asleep False"),
                  (0x02B1, 2, "SwitchedAway True"), (0x02B1, 1, "SwitchedAway False"), (0x001E, 0, "clock")])
        {
            heard.Clear();
            SendMessage(own, message, value, IntPtr.Zero);
            Wait(0.3);
            Check($"heard: {says}", heard.Contains(says), string.Join(", ", heard));
        }

        var held = desk.IsScreenHeldOn;
        _ = SetThreadExecutionState(0x80000002);
        var now = desk.IsScreenHeldOn;
        _ = SetThreadExecutionState(0x80000000);
        Check("a program keeping the screen on is noticed", now, $"before: {held}, during: {now}, after: {desk.IsScreenHeldOn}");

        var moment = desk.Now;
        Check("the time since the last touch makes sense", moment.Idle >= TimeSpan.Zero && moment.Idle <= moment.Elapsed);

        var turns = 0;
        desk.Fronted += () => turns++;
        var woke = 0;
        desk.Woke += () => woke++;
        desk.WakeAfter(TimeSpan.FromSeconds(1));
        Wait(seconds);
        Check("its own wake-up comes once", woke == 1, $"{woke}");
        Console.WriteLine($"  another window came to the front {turns} times in {seconds} s{(turns == 0 ? ", so the real event was NOT seen this time: switch windows while this runs" : "")}");
    }

    /// <summary>
    /// Windows' real event for a window coming to the front, on a desktop of this program's
    /// own that is never shown. Nothing happens on the screen and nobody loses the keyboard.
    /// </summary>
    private static void Front()
    {
        const uint everything = 0x01FF;
        var hidden = CreateDesktop("islet-usage-harness", IntPtr.Zero, IntPtr.Zero, 0, everything, IntPtr.Zero);
        Check("a desktop nobody sees", hidden != IntPtr.Zero);

        var thread = new Thread(() =>
        {
            Check("this thread is on it", SetThreadDesktop(hidden));
            using var desk = new WindowsDesk();
            var turns = 0;
            desk.Fronted += () => turns++;

            HwndSource[] windows = [.. Enumerable.Range(0, 2).Select(n => new HwndSource(new HwndSourceParameters($"harness {n}", 200, 100) { WindowStyle = 0x10CF0000 }))];
            for (var n = 0; n < 6; n++)
            {
                turns = 0;
                SetForegroundWindow(windows[n % 2].Handle);
                Wait(0.2);

                // Asked about the window, because Windows names one in front only on the desktop
                // that is on the screen.
                var program = desk.Of(windows[n % 2].Handle, out _);
                Check("a window coming to the front is heard, and is put down to this program",
                    turns > 0 && program is { Key: "dotnet.exe" or "islet.modules.usage.harness.exe" }, $"heard {turns}, {program?.Key}");
            }

            foreach (var window in windows) window.Dispose();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        CloseDesktop(hidden);
    }

    /// <summary>The real notice window, on the screen for a moment, and whether it takes the keyboard.</summary>
    private static void Notice()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadTheme(app, light: false);
        var before = GetForegroundWindow();
        var notice = new LimitNotice("Harness", TimeSpan.FromMinutes(30));
        notice.Show();
        Wait(1);
        var handle = new WindowInteropHelper(notice).Handle;
        Check("the notice came up", notice.IsVisible);
        Check("without taking the keyboard", GetForegroundWindow() != handle, $"the window in front {(GetForegroundWindow() == before ? "did not change" : "changed, and is not this one")}");
        Check("and is never on the taskbar or in Alt+Tab", (GetWindowLong(handle, -20) & 0x08000080) == 0x08000080);
        GetWindowRect(handle, out var r);
        var work = Screens.FromCursor()!.WorkArea;
        Check("in the bottom right corner", work.Right - r.Right is > 0 and < 60 && work.Bottom - r.Bottom is > 0 and < 60, $"{r.Left},{r.Top} to {r.Right},{r.Bottom}");
        Wait(12);
        Check("it goes away by itself", !notice.IsVisible);
    }

    /// <summary>
    /// What counting costs, against the same process before it counts anything. Over twenty
    /// seconds first, which is how long .NET keeps a thread it has finished with.
    /// </summary>
    private static void Idle()
    {
        // Islet has this one already: it is the thread every module's Windows events come from.
        SystemEvents.UserPreferenceChanged += static (_, _) => { };
        Wait(22);
        var bare = Count();
        var module = new UsageModule { ShowsNotice = false };
        module.Start();
        Wait(5);
        var on = Count();

        // Nobody may be at the computer now, so a pretend one does what an hour of work does
        // to a process: twelve saves, with everything .NET loads for them.
        var desk = new FakeDesk(DateTime.UtcNow, TimeZoneInfo.Local);
        using (new UsageEngine(desk, new UsageOptions(), new Choices()))
        {
            desk.Open(new ProgramId("pretend.exe", "Pretend"));
            desk.Work(TimeSpan.FromHours(1));
        }

        Wait(12);
        var saved = Count();
        Wait(10);
        var after = Count();
        module.Pause(true);
        module.DeleteEverything();
        module.Stop();
        Console.WriteLine($"  before:            {bare}");
        Console.WriteLine($"  on:                {on}");
        Console.WriteLine($"  after 12 saves:    {saved}");
        Console.WriteLine($"  10 seconds later:  {after}, {(after.Cpu - saved.Cpu).TotalMilliseconds:0} ms of processor time (this loop's own included)");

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

    /// <summary>An invented week on a pretend computer.</summary>
    private static void Pictures(string folder)
    {
        Directory.CreateDirectory(folder);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        ProgramId[] programs =
        [
            new("chrome.exe", "Google Chrome"), new("code.exe", "Visual Studio Code"), new("winword.exe", "Microsoft Word"),
            new("whatsapp.root.exe", "WhatsApp"), new("spotify.exe", "Spotify"), new("explorer.exe", "Windows Explorer"),
            new("averylongname.exe", "A program whose author gave it a really rather long name in"), new("calc.exe", "Calculator"),
        ];
        int[] minutes = [162, 121, 74, 38, 22, 9, 4, 1];

        foreach (var light in (bool[])[false, true])
        {
            app.Resources.MergedDictionaries.Clear();
            LoadTheme(app, light);
            var desk = new FakeDesk(new DateTime(2027, 1, 14, 8, 0, 0), TimeZoneInfo.Utc);
            var module = new UsageModule { OpenDesk = () => desk, ShowsNotice = false };
            for (var back = 1; back <= 9; back++)
            {
                var record = new DayRecord();
                for (var n = 0; n < programs.Length; n++) record.Add(programs[n], TimeSpan.FromMinutes(minutes[(n + back) % 5] * (back == 2 ? 0.2 : 0.9)));
                if (back != 4) UsageStore.Save(new DateOnly(2027, 1, 14).AddDays(-back), record);
            }

            module.Start();
            for (var n = 0; n < programs.Length; n++)
            {
                desk.Open(programs[n]);
                desk.Work(TimeSpan.FromMinutes(minutes[n]));
            }

            module.Limit("chrome.exe", 120);
            module.Limit("spotify.exe", 60);
            module.LeaveOut(new ProgramId("keepass.exe", "KeePass"));

            var name = light ? "light" : "dark";
            var page = new UsageView(module);
            Press(page, "Options for Visual Studio Code");
            Picture(page, 760, Path.Combine(folder, $"usage-day-{name}.png"));
            page = new UsageView(module);
            Descendants(page).OfType<System.Windows.Controls.RadioButton>().Last().IsChecked = true;
            Picture(page, 760, Path.Combine(folder, $"usage-week-{name}.png"));
            Picture(new UsageSettingsView(module), 760, Path.Combine(folder, $"usage-settings-{name}.png"));
            var notice = new LimitNotice("Google Chrome", TimeSpan.FromHours(2));
            var content = (FrameworkElement)notice.Content;
            notice.Content = null;
            Picture(content, 340, Path.Combine(folder, $"usage-notice-{name}.png"));
            module.Stop();
            UsageStore.DeleteDays();
        }

        static void Press(DependencyObject on, string name) =>
            Descendants(on).OfType<System.Windows.Controls.Button>().Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == name)
                .RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

        static IEnumerable<DependencyObject> Descendants(DependencyObject from) =>
            LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>().SelectMany(c => Descendants(c).Prepend(c));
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

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr window);

    /// <summary>The length and not the words, to tell a real window from the hidden sort.</summary>
    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextLengthW")]
    private static partial int GetWindowTextLength(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr window);

    [LibraryImport("user32.dll", EntryPoint = "CreateDesktopW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetThreadDesktop(IntPtr desktop);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseDesktop(IntPtr desktop);

    [LibraryImport("kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint state);
}
