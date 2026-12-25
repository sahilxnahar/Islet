// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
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
using Islet.Modules.EyeBreaks;
using Islet.Modules.Usage;
using Islet.Shared;

namespace Islet.Modules.FocusGuard.Harness;

/// <summary>What only a real Windows can answer. The windows that are put away are its own, on a desktop nobody sees.</summary>
internal static partial class Program
{
    private const string Usage = "pictures FOLDER | live | notice | idle | memory";
    private const string Hidden = "islet-focus-guard-harness";

    private static int _wrong;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");

        // As in Islet.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        // Whatever happens, nothing of this goes on for longer than this.
        using var end = new Timer(_ => Environment.Exit(9), null, 75_000, Timeout.Infinite);
        switch (args)
        {
            case ["pictures", var folder]: Pictures(folder); break;
            case ["live"]: OnHidden(Live); break;
            case ["window"]: return ChildWindow();
            case ["state"]: Console.WriteLine($"  here the shell says {WindowsWorld.ShellState()}, full screen {WindowsWorld.FullScreenInFront()}"); OnHidden(static () => Console.WriteLine($"  there {WindowsWorld.ShellState()}, {WindowsWorld.FullScreenInFront()}")); break;
            case ["notice"]: Notice(); break;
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
        Console.WriteLine($"  {(ok ? "ok   " : "WRONG")} {what}{(saw.Length > 0 ? $"  ({saw})" : "")}");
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
        _ = new DispatcherTimer(TimeSpan.FromMilliseconds(milliseconds), DispatcherPriority.Background, (s, _) =>
        {
            ((DispatcherTimer)s!).Stop();
            frame.Continue = false;
        }, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
    }

    // ---- pictures ----

    private sealed class NoFocus : IFocusSource
    {
        internal Focus Is { get; init; }

        public Focus Now => Is;

        public TimeSpan Left => TimeSpan.FromMinutes(20);

        public event Action? Changed
        {
            add { }
            remove { }
        }

        public void Dispose()
        {
        }
    }

    /// <summary>Nothing is ever in front.</summary>
    private sealed class NoWorld : IGuardWorld
    {
        public Moment Now => new(TimeSpan.FromHours(1), TimeSpan.Zero);

        public InFront? Front() => null;

        public Hold Busy(InFront front) => Hold.None;

        public bool PutAway(IntPtr window, string key) => true;

        public bool IsAway(IntPtr window) => true;

        public void BringBack(IntPtr window)
        {
        }

        public event Action? Fronted
        {
            add { }
            remove { }
        }

        public event Action? Woke
        {
            add { }
            remove { }
        }

        public void WakeAfter(TimeSpan? time)
        {
        }

        public void Dispose()
        {
        }
    }

    private static readonly ProgramId[] Some = [new("chat.exe", "Chat"), new("player.exe", "Moving Pictures Player"), new("steamwebhelper.exe", "A program with a name that goes on for longer than anybody would want")];

    private static void Pictures(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var light in new[] { false, true })
        {
            App(light);
            var shade = light ? "light" : "dark";
            foreach (var on in new[] { false, true })
            {
                using var module = new FocusGuardModule { OpenWorld = static () => new NoWorld(), OpenSource = () => new NoFocus { Is = on ? Focus.Running : Focus.None }, OpenPrograms = static () => [new ProgramId("mail.exe", "Mail"), .. Some] };
                module.Change(new FocusGuardOptions { Programs = on ? Some : [], Strict = on });
                module.Start();
                var page = (FocusGuardSettingsView)module.CreateSettingsView();
                Paint(page, 640, Path.Combine(folder, $"guard-page-{(on ? "on" : "off")}-{shade}.png"), () =>
                {
                    if (!on) Press(page, "Add one that is open");
                });
            }

            using var quiet = new FocusGuardModule();
            var all = new StackPanel();
            foreach (var (what, about) in new[] { (Said.Offer, Some[0]), (Said.PutAway, Some[1]), (Said.WouldNot, Some[2]) })
            {
                var notice = new GuardNotice(quiet);
                notice.Fill(new Saying(what, about, 1));
                all.Children.Add(Inside(notice));
                notice.Close();
            }

            all.Children.Add(new Border { Child = OverNotice.Inside(), Padding = new Thickness(16) });
            Paint(all, 380, Path.Combine(folder, $"guard-notice-{shade}.png"));
        }

        static FrameworkElement Inside(Window window)
        {
            var inside = (FrameworkElement)window.Content;
            window.Content = null;
            inside.Margin = new Thickness(0, 0, 0, 16);
            System.Windows.Documents.TextElement.SetFontFamily(inside, new FontFamily("Segoe UI Variable Text, Segoe UI"));
            return inside;
        }
    }

    private static void Press(DependencyObject page, string label) =>
        Below(page).OfType<Button>().First(b => b.Content as string == label).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    private static IEnumerable<DependencyObject> Below(DependencyObject from)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var deeper in Below(child)) yield return deeper;
        }
    }

    private static void Paint(FrameworkElement view, double width, string file, Action? before = null)
    {
        var frame = new Border { Child = view, Padding = new Thickness(16), Width = width + 32 };
        frame.SetResourceReference(Border.BackgroundProperty, "Bg");

        // In a window that is never shown, because a page draws itself only while it is in one.
        using var source = new HwndSource(new HwndSourceParameters("picture", (int)width + 32, 1700) { WindowStyle = unchecked((int)0x80000000), PositionX = -30000 }) { RootVisual = frame };
        before?.Invoke();
        Wait(60);
        frame.Measure(new Size(width + 32, 1700));
        frame.Arrange(new Rect(0, 0, width + 32, Math.Min(1700, frame.DesiredSize.Height)));
        Wait(60);
        var bitmap = new RenderTargetBitmap((int)frame.ActualWidth, (int)frame.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
        Console.WriteLine($"  {file}");
        frame.Child = null;
    }

    // ---- real windows, on a desktop nobody sees ----

    private static void OnHidden(Action what)
    {
        const uint everything = 0x01FF;
        var hidden = CreateDesktop(Hidden, IntPtr.Zero, IntPtr.Zero, 0, everything, IntPtr.Zero);
        See("a desktop nobody sees", hidden != IntPtr.Zero);
        var thread = new Thread(() =>
        {
            See("this thread is on it", SetThreadDesktop(hidden));
            what();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        CloseDesktop(hidden);
    }

    /// <summary>Another program with a window to be put away. It does what it is told on its input.</summary>
    private static int ChildWindow()
    {
        var thread = new Thread(static () =>
        {
            // By name, and never the desktop somebody is working on.
            var hidden = OpenDesktop(Hidden, 0, false, 0x01FF);
            if (hidden == IntPtr.Zero || !SetThreadDesktop(hidden)) Environment.Exit(3);

            var text = new TextBox { Text = "half a sentence that was being" };
            var window = new Window { Title = "harness", Width = 400, Height = 300, Content = text };
            var small = new Window { Title = "small", Width = 200, Height = 100, WindowStyle = WindowStyle.ToolWindow, ResizeMode = ResizeMode.NoResize };
            window.Show();
            var handle = new WindowInteropHelper(window).Handle;
            Console.WriteLine(handle);
            var dispatcher = Dispatcher.CurrentDispatcher;
            new Thread(() =>
            {
                while (Console.ReadLine() is { } line) dispatcher.BeginInvoke(() => Told(line));
                Environment.Exit(0);
            }) { IsBackground = true }.Start();
            Dispatcher.Run();

            void Told(string line)
            {
                switch (line)
                {
                    case "away": window.WindowState = WindowState.Minimized; break;
                    case "front": window.WindowState = WindowState.Normal; SetForegroundWindow(handle); break;
                    case "ask": dispatcher.BeginInvoke(() => MessageBox.Show(window, "Save?", "harness", MessageBoxButton.YesNo)); break;
                    case "small": small.Show(); SetForegroundWindow(new WindowInteropHelper(small).Handle); Console.WriteLine(new WindowInteropHelper(small).Handle); return;
                    case "text": Console.WriteLine($"{text.Text}, {window.WindowState}"); return;
                }

                Console.WriteLine("done");
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return 0;
    }

    /// <summary>
    /// The highest one of the other program that can be seen and is not small, which is what the
    /// one in front is here. Windows has some of its own there.
    /// </summary>
    private static IntPtr Top() => Order().Where(static w => w.Process != Environment.ProcessId && !IsIconic(w.Handle) &&
        (w.Class == "#32770" || w.Class.StartsWith("HwndWrapper", StringComparison.Ordinal))).Select(static w => w.Handle).FirstOrDefault();

    private static void Live()
    {
        // Windows says which window comes to the front only for this program's own, on a desktop
        // that is not on the screen. So two of those take turns to make the real event happen,
        // and what is in front then is the other program's.
        using var one = new HwndSource(new HwndSourceParameters("one", 200, 100) { WindowStyle = 0x10CF0000 });
        using var two = new HwndSource(new HwndSourceParameters("two", 200, 100) { WindowStyle = 0x10CF0000 });
        var turn = 0;
        void Event()
        {
            SetForegroundWindow((turn++ % 2 == 0 ? one : two).Handle);
            Wait(200);
        }

        using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "window") { RedirectStandardOutput = true, RedirectStandardInput = true, UseShellExecute = false })!;
        try
        {
            var window = new IntPtr(long.Parse(child.StandardOutput.ReadLine()!, CultureInfo.InvariantCulture));
            string Tell(string what)
            {
                child.StandardInput.WriteLine(what);
                var said = child.StandardOutput.ReadLine()!;
                Wait(250);
                return said;
            }

            var heard = 0;
            using (var world = new WindowsGuardWorld { WindowInFront = Top, ShellState = static () => 5 })
            {
                world.Fronted += () => heard++;
                Event();
                Event();
                See("a window that comes to the front is heard", heard > 0, $"{heard}");
                var front = world.Front();
                See("and which program it is", front is { IsIslet: false } && front.Value.Window == window, $"{front?.Program.Key}");
                if (front is not { } it) return;

                See("it is asking nothing", !WindowsGuardWorld.IsAsking(window));
                See("nothing is done to it as another program's", world.PutAway(window, "something-else.exe") && !world.IsAway(window));
                See("it is put away", world.PutAway(window, it.Program.Key));
                Wait(400);
                See("  and is small", world.IsAway(window));
                See("  with what was typed still in it", Tell("text") == "half a sentence that was being, Minimized");
                world.BringBack(window);
                Wait(400);
                See("and back", !world.IsAway(window) && Tell("text") == "half a sentence that was being, Normal");

                var small = new IntPtr(long.Parse(Tell("small"), CultureInfo.InvariantCulture));
                See("one with no minimise button is not", !world.PutAway(small, it.Program.Key) && !world.IsAway(small));

                Tell("ask");
                Wait(400);
                See("a message box in front of it: it is asking something", WindowsGuardWorld.IsAsking(window) && WindowsGuardWorld.IsAsking(Top()), $"{WindowsGuardWorld.IsAsking(window)}, {WindowsGuardWorld.IsAsking(Top())}, {string.Join(" ", Order().Where(w => w.Process == child.Id).Select(static w => w.Class[..Math.Min(12, w.Class.Length)]))}");
                var busy = world.Busy(new InFront(Top(), it.Program));
                See("  and so it is left alone", busy == Hold.Asking, $"{busy}");
            }

            child.StandardInput.Close();
            child.WaitForExit(3000);
        }
        finally
        {
            if (!child.HasExited) child.Kill();
        }

        // All of it together: the rules, the real event and another program, one after the other.
        foreach (var strict in new[] { false, true })
        {
            using var other = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "window") { RedirectStandardOutput = true, RedirectStandardInput = true, UseShellExecute = false })!;
            var window = new IntPtr(long.Parse(other.StandardOutput.ReadLine()!, CultureInfo.InvariantCulture));
            var key = Path.GetFileName(Environment.ProcessPath!).ToLowerInvariant();
            using var engine = new GuardEngine(() => new WindowsGuardWorld { WindowInFront = Top, ShellState = static () => 5 }, new FocusGuardOptions { Programs = [new ProgramId(key, "Harness")], Strict = strict });
            Say("away");
            engine.StartOwn(TimeSpan.FromMinutes(1));
            Wait(500);
            See($"{(strict ? "strict" : "asking")}: a block, and nothing in front", engine is { IsWatching: true, Saying: null });
            Say("front");
            See("  one is there, and until Windows says so nothing is done", engine.Saying is null);
            Event();

            // Strict waits for a pause in the real keys and mouse, so it can take as long as somebody types.
            var want = strict ? Said.PutAway : Said.Offer;
            for (var i = 0; i < 100 && engine.Saying?.What != want; i++) Wait(100);
            See("  the window comes to the front, and so does the notice", engine.Saying is { } saying && saying.What == want, $"{engine.Saying?.What}, {engine.Hold}");
            if (strict)
            {
                Wait(500);
                See("  it is small", IsIconic(window));
                engine.FiveMinutes();
                Wait(500);
                See("  five minutes bring it back", !IsIconic(window));
            }
            else
            {
                See("  nothing has been done to it", !IsIconic(window));
                engine.BackToWork();
                Wait(500);
                See("  back to work makes it small", IsIconic(window));
            }

            void Say(string what)
            {
                other.StandardInput.WriteLine(what);
                other.StandardOutput.ReadLine();
                Wait(200);
            }

            engine.Stop();
            See("  stopped, and nothing listens", !engine.HasWorld);
            other.StandardInput.Close();
            if (!other.WaitForExit(3000)) other.Kill();
        }
    }

    // ---- on the real screen, for a second ----

    private static void Notice()
    {
        App();
        using var module = new FocusGuardModule();
        var before = GetForegroundWindow();
        var notice = new GuardNotice(module);
        notice.Say(new Saying(Said.Offer, new ProgramId("harness.exe", "Harness, for a second"), 1));
        Wait(1000);
        var ours = WindowsOf(Environment.ProcessId);
        See("the notice is there", ours.Count == 1);
        See("without taking the keyboard", !ours.Exists(w => w.Handle == GetForegroundWindow()), GetForegroundWindow() == before ? "the window in front did not change" : "the window in front changed, to something else");
        notice.Dispose();
        Wait(100);
        See("and gone", WindowsOf(Environment.ProcessId).Count == 0);
    }

    // ---- what it costs ----

    private static double Cpu() => Process.GetCurrentProcess().TotalProcessorTime.TotalMilliseconds;

    private static void Each(string what, int times, Action one)
    {
        one();
        var began = Stopwatch.GetTimestamp();
        for (var i = 0; i < times; i++) one();
        Console.WriteLine($"  {what}: {Stopwatch.GetElapsedTime(began).TotalMilliseconds / times:0.000} ms");
    }

    /// <summary>With nothing chosen, so that nothing can be put away whatever somebody has open.</summary>
    private static void Idle()
    {
        App();
        Report("before");
        using var module = new FocusGuardModule();
        module.Change(new FocusGuardOptions { Programs = [new ProgramId("no-such-program.exe", "Nothing")] });
        module.Start();
        Wait(300);
        Report("switched on, no block");
        Measure("  that", 10);
        See("  nothing listens", !module.Engine!.HasWorld);
        module.StartBlock(10);
        Wait(300);
        Report("during a block");
        Measure("  that", 15);
        module.Engine.Stop();
        Report("after it");

        using var world = new WindowsGuardWorld();
        Each("each time another window comes to the front: which program it is", 200, () => _ = world.Front());
        Console.WriteLine("  only for a program on the list:");
        Each("    the whole screen, or a presentation", 100, () => _ = WindowsWorld.ShellState() is 2 or 3 or 4 || WindowsWorld.FullScreenInFront());
        Each("    a call", 50, () => _ = Calls.IsOn("no-such-program.exe", WindowsGuardWorld.KeyOf));
        Console.WriteLine($"    programs listening to a microphone at this moment: {Calls.Listening(WindowsGuardWorld.KeyOf).Count}");
        Each("  the list of what is open, when somebody asks for it", 5, () => _ = OpenApps.Now());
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
        using var module = new FocusGuardModule();
        module.Start();
        for (var i = 1; i <= 40; i++)
        {
            module.StartBlock(5);
            var notice = new GuardNotice(module);
            notice.Say(new Saying(Said.Offer, new ProgramId("harness.exe", "Harness"), 1));
            Wait(50);
            if (i == 1) Report("with a notice");
            notice.Dispose();
            module.Engine!.Stop();
            using (var source = new HwndSource(new HwndSourceParameters("page", 800, 1000) { WindowStyle = unchecked((int)0x80000000), PositionX = -30000 }) { RootVisual = (Visual)module.CreateSettingsView() }) Wait(40);
            Wait(30);
            if (i is 1 or 10 or 20 or 30 or 40) Report($"closed, {i} times");
        }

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

    // ---- Windows ----

    private static List<(IntPtr Handle, ScreenRect Bounds, string Class)> WindowsOf(int process) =>
        [.. Order().Where(w => w.Process == process).Select(w => (w.Handle, w.Bounds, w.Class))];

    /// <summary>Every window that can be seen, the one in front first.</summary>
    private static List<(IntPtr Handle, ScreenRect Bounds, string Class, int Process)> Order()
    {
        var found = new List<(IntPtr, ScreenRect, string, int)>();
        WindowProc each = (window, extra) =>
        {
            if (!IsWindowVisible(window)) return true;
            _ = GetWindowThreadProcessId(window, out var owner);
            GetWindowRect(window, out var r);
            var name = new char[128];
            found.Add((window, new ScreenRect(r.Left, r.Top, r.Right, r.Bottom), new string(name, 0, GetClassName(window, name, name.Length)), (int)owner));
            return true;
        };
        EnumWindows(Marshal.GetFunctionPointerForDelegate(each), IntPtr.Zero);
        GC.KeepAlive(each);
        return found;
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
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(IntPtr window);

    [LibraryImport("user32.dll", EntryPoint = "CreateDesktopW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);

    [LibraryImport("user32.dll", EntryPoint = "OpenDesktopW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr OpenDesktop(string name, uint flags, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint access);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetThreadDesktop(IntPtr desktop);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseDesktop(IntPtr desktop);

    [LibraryImport("user32.dll")]
    private static partial uint GetGuiResources(IntPtr process, uint kind);
}
