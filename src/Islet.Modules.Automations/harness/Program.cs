// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.Automations.Harness;

/// <summary>
/// The parts only a real Windows can answer.
/// Usage: reads | messages | apps | front | notice | idle | again | pictures FOLDER
/// </summary>
internal static partial class Program
{
    private static readonly string Self = Path.GetFileName(Environment.ProcessPath!).ToLowerInvariant();

    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        switch (args.FirstOrDefault())
        {
            case "window": Helper(double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture), args.Length > 2); break;
            case "reads": Reads(); break;
            case "messages": Messages(); break;
            case "apps": AppsLive(); break;
            case "front": FrontLive(); break;
            case "notice": Notice(); break;
            case "idle": Idle(); break;
            case "again": Again(); break;
            case "pictures" when args.Length > 1: Pictures(args[1]); break;
            default: Console.WriteLine("reads | messages | apps | front | notice | idle | again | pictures FOLDER"); return 2;
        }

        return _failed == 0 ? 0 : 1;
    }

    private static void Check(string what, bool ok, string? saw = null)
    {
        if (!ok) _failed++;
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}{(saw is null ? "" : $"  ({saw})")}");
    }

    /// <summary>The program that is opened and closed: one small window, gone by itself. It takes the keyboard only when told to.</summary>
    private static void Helper(double seconds, bool toTheFront)
    {
        var app = new Application();
        var window = new Window
        {
            Title = "Islet check", Width = 220, Height = 90, ShowActivated = toTheFront, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new TextBlock { Text = "A check of Islet. It closes by itself.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8) },
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        timer.Tick += (_, _) => window.Close();
        timer.Start();
        app.Run(window);
    }

    /// <summary>What each thing reads as here. Counts and lengths, because the names are somebody's own.</summary>
    private static void Reads()
    {
        using var pc = new WindowsPc();
        var power = pc.Power;
        Check("the battery reads", power.Source != PowerSource.Unknown && power.PercentRemaining is >= 0 and <= 100, $"battery {power.HasBattery}, {power.Source}");
        Check("the monitors have ids and names", pc.Monitors.Count > 0 && pc.Monitors.All(m => m.Id.Length > 0 && m.Name.Length > 0), $"{pc.Monitors.Count}");
        Check("so do the sound devices", pc.SoundDevices.Count > 0 && pc.SoundDevices.All(d => d.Id.Length > 0 && d.Name.Length > 0), $"{pc.SoundDevices.Count}");

        string? wifi = null;
        var took = Took(() => wifi = Task.Run(WifiName.Read).Result);
        Check("the network has a name, without asking where the PC is", wifi!.Length > 0, $"{wifi.Length} letters, {took:0} ms");
        Check("how long nobody has touched it reads", pc.Idle >= TimeSpan.Zero && pc.Idle < pc.Elapsed, $"{pc.Idle.TotalSeconds:0} s");
        Console.WriteLine($"        something keeps the screen on now: {pc.IsScreenHeldOn}");

        IReadOnlyList<OpenApp> apps = [];
        _ = pc.OpenApps();
        took = Took(() => apps = pc.OpenApps());
        Check("the open programs are found", apps.Count > 0 && apps.All(a => a.Window != IntPtr.Zero && a.Key.EndsWith(".exe", StringComparison.Ordinal)), $"{apps.Count} programs, {took:0.0} ms for one look");
        Check("each window belongs to its program", apps.All(a => pc.Belongs(a.Window, a.Key)));
        Check("each of them is running", apps.All(a => pc.IsRunning(a.Key)) && !pc.IsRunning("no-such-program-as-this.exe"));
        List<(string Key, string Name)> names = [];
        took = Took(() => names = new Apps().OpenByName());
        Check("and they have names to choose from", names.Count > 0 && names.TrueForAll(n => n.Name.Length > 0), $"{names.Count} names, {took:0} ms");
        Check("Islet itself has no window to act on here", pc.WindowInFront(beneathIslet: false) is var front && (front == IntPtr.Zero || apps.Any(a => pc.Belongs(front, a.Key))));

        static double Took(Action what)
        {
            var began = Stopwatch.GetTimestamp();
            what();
            return Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        }
    }

    /// <summary>Windows' own messages, sent to this process alone, and what Windows says by itself on being asked.</summary>
    private static void Messages()
    {
        using var pc = new WindowsPc();
        var heard = new List<Source>();
        pc.Changed += heard.Add;

        pc.Listen(Source.Cable | Source.Battery);
        Wait(1);
        Check("Windows tells of the cable and the battery when it is asked to", heard.Contains(Source.Cable) && heard.Contains(Source.Battery), string.Join(", ", heard));

        pc.Listen(Source.Unlock | Source.Wake | Source.Clock | Source.Monitors);
        Wait(0.5);
        heard.Clear();
        var window = OwnBroadcastWindow();
        SendMessage(window, 0x02B1, 8, IntPtr.Zero);
        SendMessage(window, 0x0218, 0x7, IntPtr.Zero);
        SendMessage(window, 0x001E, 0, IntPtr.Zero);
        SendMessage(window, 0x007E, 0, IntPtr.Zero);
        Wait(1);
        foreach (var source in new[] { Source.Unlock, Source.Wake, Source.Clock, Source.Monitors }) Check($"heard: {source}", heard.Contains(source));
        heard.Clear();
        SendMessage(window, 0x02B1, 7, IntPtr.Zero);
        SendMessage(window, 0x0218, 0x4, IntPtr.Zero);
        Wait(0.5);
        Check("locking and going to sleep are neither", heard.Count == 0, string.Join(", ", heard));

        pc.Listen(Source.Sound | Source.Wifi);
        Wait(0.5);
        Check("the sound devices and the network are still there while they are followed", pc.SoundDevices.Count > 0 && pc.Wifi.Length > 0);
        pc.Listen(Source.None);
        heard.Clear();
        SendMessage(window, 0x02B1, 8, IntPtr.Zero);
        SendMessage(window, 0x0218, 0x7, IntPtr.Zero);
        Wait(0.5);
        Check("with nothing asked for, nothing is heard", heard.Count == 0, string.Join(", ", heard));

        TimeSpan? rang = null;
        var began = pc.Elapsed;
        pc.Rang += () => rang = pc.Elapsed - began;
        pc.RingIn(TimeSpan.FromSeconds(1));
        Wait(1.5);
        Check("the timer goes off once, on time", rang is { TotalSeconds: > 0.95 and < 1.3 }, $"{rang?.TotalMilliseconds:0} ms");
    }

    /// <summary>A whole rule from Windows to the end: a shortcut is opened, its program starts, and closes.</summary>
    private static void AppsLive()
    {
        var folder = Path.Combine(Log.Directory, "live");
        Directory.CreateDirectory(folder);
        var shortcut = Path.Combine(folder, "Islet check.lnk");
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic link = shell.CreateShortcut(shortcut);
        link.TargetPath = Environment.ProcessPath;
        link.Arguments = "window 4";
        link.Save();

        var notices = new List<(string Text, double At)>();
        var clock = Stopwatch.StartNew();
        var host = new ModuleHost();
        var module = new AutomationsModule { ShowNotice = text => notices.Add((text, clock.Elapsed.TotalSeconds)) };
        host.Register(module);
        module.Connect(host, null);
        module.Put(Rule(Happening.AppStarts, Self, new Step { Do = StepKind.Notice, Text = "started" }));
        module.Put(Rule(Happening.AppCloses, Self, new Step { Do = StepKind.Notice, Text = "closed" }));
        var opens = Rule(Happening.IsletStarts, "", new Step { Do = StepKind.Open, Path = shortcut });
        module.Put(opens);
        host.Start(module);
        Wait(1);
        var before = GetForegroundWindow();
        clock.Restart();
        module.IsletStarted();
        Wait(12);

        Check("Islet starting opened the shortcut", module.Runs.Of(opens.Id) is { Failed: false, What: "Done." }, module.Runs.Of(opens.Id)?.What);
        Check("the program starting was noticed, once", notices.Count(n => n.Text == "started") == 1, $"{notices.FirstOrDefault(n => n.Text == "started").At:0.0} s after");
        Check("and closing, once", notices.Count(n => n.Text == "closed") == 1, $"{notices.FirstOrDefault(n => n.Text == "closed").At:0.0} s after");
        Console.WriteLine($"        the window in front {(GetForegroundWindow() == before ? "did not change" : "changed meanwhile")}");
        host.Stop(module);
    }

    /// <summary>The one that takes the keyboard for two seconds, so it waits until nobody is using the PC.</summary>
    private static void FrontLive()
    {
        using var look = new WindowsPc();
        for (var tries = 0; look.Idle < TimeSpan.FromSeconds(20); tries++)
        {
            if (tries == 40)
            {
                Console.WriteLine("  not tried: somebody is using this PC");
                return;
            }

            Wait(1);
        }

        var notices = new List<string>();
        var host = new ModuleHost();
        var module = new AutomationsModule { ShowNotice = notices.Add };
        host.Register(module);
        module.Connect(host, null);
        module.Put(Rule(Happening.AppInFront, Self, new Step { Do = StepKind.Notice, Text = "in front" }));
        host.Start(module);
        using var helper = Process.Start(Environment.ProcessPath!, "window 2 front");
        AllowSetForegroundWindow(helper.Id);
        Wait(5);
        Check("a program coming to the front is noticed, once", notices.Count == 1, $"{notices.Count}");
        host.Stop(module);
    }

    private static Rule Rule(Happening on, string key, params Step[] steps) =>
        new Rule { On = true, When = new Trigger { On = on, Key = key, Name = key, Number = 10, At = new TimeOnly(3, 0) }, Do = steps }.Tidied();

    /// <summary>The real notice, for a moment in the corner of the screen.</summary>
    private static void Notice()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadTheme(app, light: false);
        var before = GetForegroundWindow();
        var module = new AutomationsModule();
        module.Put(Rule(Happening.Unlocked, "", [.. Enumerable.Range(1, 6).Select(n => new Step { Do = StepKind.Notice, Text = $"Notice {n} from a check of Islet" })]));
        module.Start();
        module.Engine!.RunByHand(module.Store.Rules[0], IntPtr.Zero);
        Wait(1.5);

        var windows = app.Windows.OfType<RuleNotice>().ToArray();
        Check("six notices are one window, with the last four", windows is [{ IsVisible: true }] && windows[0].Lines.Count() == 4 && windows[0].Lines.Last().StartsWith("Notice 6", StringComparison.Ordinal));
        var handle = new WindowInteropHelper(windows[0]).Handle;
        Check("it does not take the keyboard", GetForegroundWindow() != handle, $"the window in front {(GetForegroundWindow() == before ? "did not change" : "changed, and is not this one")}");
        Check("and is never on the taskbar or in Alt+Tab", (GetWindowLong(handle, -20) & 0x08000080) == 0x08000080);
        Check("nor is it taken for a program that opened", !new Apps().Open().Exists(a => a.Window == handle));
        module.Stop();
        Wait(0.3);
        Check("switched off, it goes", !app.Windows.OfType<RuleNotice>().Any());
    }

    /// <summary>
    /// What it costs to wait, against the same process before. Twenty seconds each time, which is
    /// how long .NET keeps a thread it has finished with.
    /// </summary>
    private static void Idle()
    {
        // Islet has these already: the thread every module's Windows events come from, and WPF.
        SystemEvents.UserPreferenceChanged += static (_, _) => { };
        using var warm = new HwndSource(new HwndSourceParameters("warm", 1, 1) { WindowStyle = unchecked((int)0x80000000) });
        Wait(21);
        var bare = Count();

        var module = new AutomationsModule { ShowNotice = _ => { } };
        module.Start();
        Wait(4);
        var nothing = Count();
        Wait(10);
        var nothingLater = Count();

        // One for every source there is, and none that will go off here.
        var say = new Step { Do = StepKind.Notice, Text = "x" };
        foreach (var rule in new[]
        {
            Rule(Happening.Unplugged, "", say), Rule(Happening.BatteryBelow, "", say), Rule(Happening.AppStarts, "none.exe", say),
            Rule(Happening.AppInFront, "none.exe", say), Rule(Happening.TimeOfDay, "", say), Rule(Happening.Woke, "", say),
            Rule(Happening.Idle, "", say) with { When = new Trigger { On = Happening.Idle, Number = 600 } },
            Rule(Happening.MonitorConnected, "", say), Rule(Happening.SoundDeviceGoes, "", say), Rule(Happening.WifiLeft, "none", say),
        })
            module.Put(rule);
        Wait(21);
        var ten = Count();
        Wait(10);
        var tenLater = Count();

        Console.WriteLine($"  before:               {bare}");
        Console.WriteLine($"  on, with no rules:    {nothing}");
        Console.WriteLine($"    over ten seconds:   {(nothingLater.Cpu - nothing.Cpu).TotalMilliseconds:0} ms of processor time (this loop's own included)");
        Console.WriteLine($"  ten rules, all kinds: {ten}; waiting for {module.Engine!.Waiting} times on one timer, listening to {module.Engine.Listening}");
        Console.WriteLine($"    over ten seconds:   {(tenLater.Cpu - ten.Cpu).TotalMilliseconds:0} ms of processor time");
        module.Stop();
        Wait(1);
        Console.WriteLine($"  switched off:         {Count()}");

        static Cost Count()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            using var me = Process.GetCurrentProcess();
            return new Cost(me.Threads.Count, me.HandleCount, me.PrivateMemorySize64 / 1048576.0, me.TotalProcessorTime);
        }
    }

    /// <summary>Everything listened to and let go forty times over. What stays the first time must not grow.</summary>
    private static void Again()
    {
        using var pc = new WindowsPc();
        using var me = Process.GetCurrentProcess();
        var handles = new List<int>();
        for (var round = 0; round < 5; round++)
        {
            for (var i = 0; i < 8; i++)
            {
                pc.Listen((Source)511);
                Wait(0.1);
                pc.Listen(Source.None);
                Wait(0.05);
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Wait(0.5);
            me.Refresh();
            handles.Add(me.HandleCount);
        }

        Check("listening again and again leaves nothing more behind", handles[^1] - handles[1] < 12, string.Join(", ", handles));
    }

    private readonly record struct Cost(int Threads, int Handles, double PrivateMb, TimeSpan Cpu)
    {
        public override string ToString() => $"{Threads} threads, {Handles} handles, {PrivateMb:0.0} MB private";
    }

    private sealed class Lamp : IModule, IOffersCommands
    {
        public string Id => "display";

        public string Name => "Display brightness";

        public string Description => "";

        public bool EnabledByDefault => true;

        public bool IsAvailable => true;

        public string? UnavailableReason => null;

        public void Start()
        {
        }

        public void Stop()
        {
        }

        public IEnumerable<ModuleCommand> Commands() =>
        [
            new() { Id = "display.brightness.50", Title = "Set the brightness to 50%", Run = _ => null },
            new() { Id = "display.dim", Title = "Dim every screen", Subtitle = "Darker than the screen itself goes", Run = _ => null },
            new() { Id = "display.forget", Title = "Forget every monitor", Confirm = "Sure?", Run = _ => null },
        ];
    }

    private static void Pictures(string folder)
    {
        Directory.CreateDirectory(folder);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (var light in (bool[])[false, true])
        {
            app.Resources.MergedDictionaries.Clear();
            LoadTheme(app, light);
            var name = light ? "light" : "dark";

            var host = new ModuleHost();
            var lamp = new Lamp();
            var module = new AutomationsModule { ShowNotice = _ => { } };
            host.Register(lamp);
            host.Register(module);
            module.Connect(host, null);
            host.StartAll();

            var good = Rule(Happening.Unlocked, "", new Step { Do = StepKind.Command, Module = "display", ModuleName = lamp.Name, Command = "display.dim", Title = "Dim every screen" }) with { Name = "Good evening" };
            module.Put(good);
            module.Engine!.RunByHand(good, IntPtr.Zero);
            module.Put(Examples.All[0] with { Id = Guid.NewGuid() });
            var often = Rule(Happening.AppStarts, "notepad.exe", new Step { Do = StepKind.Notice, Text = "Notepad again" });
            module.Put(often);
            module.Runs.Put(often.Id, new LastRun { Stopped = "it went off more than 10 times in a minute" });
            module.Store.Put(Rule(Happening.MonitorConnected, "", new Step { Do = StepKind.Open, Path = @"C:\Windows\notepad.exe" }));

            Picture(new AutomationsView(module), 760, Path.Combine(folder, $"automations-{name}.png"));
            Picture(new RuleEditor(module, Examples.All[4] with { If = new Conditions { From = new TimeOnly(9, 0), To = new TimeOnly(17, 0) }, Do = [.. Examples.All[0].Do, new Step { Do = StepKind.Notice, Text = "Good morning", Wait = 10 }] }, _ => { }), 760, Path.Combine(folder, $"editor-{name}.png"));
            Picture(new CommandPicker(module.Others, _ => { }), 760, Path.Combine(folder, $"picker-{name}.png"));
            Picture((FrameworkElement)module.CreateSettingsView(), 760, Path.Combine(folder, $"settings-{name}.png"));
            host.StopAll();
            foreach (var file in Directory.GetFiles(Log.Directory, "automations*")) File.Delete(file);
        }
    }

    /// <summary>Drawn in memory. Nothing appears on the screen.</summary>
    private static void Picture(FrameworkElement view, double width, string file)
    {
        var frame = new Border { Child = view, Padding = new Thickness(16), Width = width + 32 };
        frame.SetResourceReference(Border.BackgroundProperty, "Bg");
        using var source = new HwndSource(new HwndSourceParameters("picture", (int)width + 32, 1700) { WindowStyle = unchecked((int)0x80000000), PositionX = -30000 })
        {
            RootVisual = frame,
        };
        Wait(0.3);
        frame.Measure(new Size(width + 32, 1700));
        frame.Arrange(new Rect(0, 0, width + 32, Math.Min(1700, frame.DesiredSize.Height)));
        Wait(0.3);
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

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int process);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong(IntPtr window, int index);
}
