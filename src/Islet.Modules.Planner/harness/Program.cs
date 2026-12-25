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
using Islet.Modules.Timers;
using Islet.Modules.Timers.Tests;

namespace Islet.Modules.Planner.Harness;

/// <summary>What only a real Windows can answer.</summary>
internal static partial class Program
{
    private const string Usage = "pictures FOLDER | notes | notice | kill | idle | memory [ROUNDS] | plain [ROUNDS]";

    private static int _wrong;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");

        // As in Islet.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        // Whatever happens, nothing of this is on a screen for longer than this.
        using var end = new Timer(_ => Environment.Exit(9), null, args switch { ["child"] => 6000, [_, _] when args[0] is "memory" or "plain" => 600_000, _ => 58_000 }, Timeout.Infinite);
        switch (args)
        {
            case ["pictures", var folder]: Pictures(folder); break;
            case ["notes"]: Notes(); break;
            case ["notice"]: Notice(); break;
            case ["kill"]: Kill(); break;
            case ["child"]: Child(); break;
            case ["idle"]: Idle(); break;
            case ["memory"]: Memory(28); break;
            case ["memory", var rounds]: Memory(int.Parse(rounds, CultureInfo.InvariantCulture)); break;
            case ["plain", var rounds]: Plain(int.Parse(rounds, CultureInfo.InvariantCulture)); break;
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
        // Here nothing runs inside the dispatcher until it is pumped, so what waits has to be told where to go on.
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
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

    private sealed class NoNote : INoteWindow
    {
        public void Show(Note note)
        {
        }

        public void MoveTo(ScreenRect where)
        {
        }

        public void Enter()
        {
        }

        public void Close()
        {
        }
    }

    private static void Pictures(string folder)
    {
        Directory.CreateDirectory(folder);
        var ics = Path.Combine(Log.Directory, "Family.ics");
        Directory.CreateDirectory(Log.Directory);
        File.WriteAllText(ics, """
            BEGIN:VCALENDAR
            BEGIN:VEVENT
            UID:1
            DTSTART:20260703T130000Z
            SUMMARY:Dentist
            LOCATION:High Street
            END:VEVENT
            BEGIN:VEVENT
            UID:2
            DTSTART:20260601T080000Z
            RRULE:FREQ=WEEKLY;BYDAY=TU,TH
            SUMMARY:Swimming lesson at the big pool
            END:VEVENT
            BEGIN:VEVENT
            UID:3
            DTSTART:20260703T170000Z
            SUMMARY:Dinner with Asha
            END:VEVENT
            BEGIN:VEVENT
            UID:4
            DTSTART:20260703T190000Z
            SUMMARY:Film
            END:VEVENT
            BEGIN:VEVENT
            UID:5
            DTSTART;VALUE=DATE:20260703
            DTEND;VALUE=DATE:20260706
            SUMMARY:Asha is visiting
            END:VEVENT
            END:VCALENDAR
            """);

        foreach (var light in new[] { false, true })
        {
            App(light);
            var shade = light ? "light" : "dark";
            var clock = new FakeClock(new DateTime(2026, 7, 1, 9, 0, 0, DateTimeKind.Utc), TimeZoneInfo.FindSystemTimeZoneById("GMT Standard Time"));
            using var module = new PlannerModule
            {
                OpenClock = () => clock, OpenAlarm = () => clock, Bell = new FakeBell(), Soon = static a => a(), ShowsNotice = false, OpenNote = static (_, _) => new NoNote(),
            };
            module.Start();
            var todos = module.Todos!;
            Add("Put the bins out every Tuesday at 08:00 starting 7 July");
            Add("Pay the rent every month on the 31st");
            Add("Send the report friday 3pm");
            Add("Buy milk");
            Add("Water the plants today");
            Add("Call the bank at 11:00");
            Add("Ask about the boiler, and whether the engineer who came last time can come again before the end of the month because the part is on order");
            todos.Tick(Add("Book the train").Id);
            todos.Tick(Add("Post the parcel").Id);
            clock.PassUntil(12, 30);
            var notice = Inside(todos.Due);
            var late = Inside([.. todos.Due, new DueTodo(Guid.NewGuid(), "Water the plants", new DateOnly(2026, 6, 30), null, true, 0), new DueTodo(Guid.NewGuid(), "Put the bins out", new DateOnly(2026, 6, 30), new TimeOnly(8, 0), true, 2),
                new DueTodo(Guid.NewGuid(), "Ask about the boiler, and whether the engineer who came last time can come again before the end of the month", new DateOnly(2026, 7, 1), new TimeOnly(12, 0), false, 0),
                new DueTodo(Guid.NewGuid(), "5", new DateOnly(2026, 7, 1), null, false, 0), new DueTodo(Guid.NewGuid(), "6", new DateOnly(2026, 7, 1), null, false, 0)]);
            Paint(notice, 380, Path.Combine(folder, $"planner-notice-{shade}.png"));
            Paint(late, 380, Path.Combine(folder, $"planner-notices-{shade}.png"));

            var page = (PlannerView)module.CreateWorkspaceView();
            Paint(page, 760, Path.Combine(folder, $"planner-today-{shade}.png"), () => page.Type("Call the bank tomorrow 4pm"));
            page = (PlannerView)module.CreateWorkspaceView();
            Paint(page, 760, Path.Combine(folder, $"planner-later-{shade}.png"), () =>
            {
                page.Type("Call the bank next friday");
                Pick(page, 4);
            });
            page = (PlannerView)module.CreateWorkspaceView();
            Paint(page, 760, Path.Combine(folder, $"planner-done-{shade}.png"), () => Pick(page, 5));

            module.Change(o => o.Calendars = [ics, "C:\\gone\\Old work.ics"]);
            page = new PlannerView(module, PlannerTab.Calendar);
            Paint(page, 760, Path.Combine(folder, $"planner-month-{shade}.png"), () =>
            {
                Wait(700);
                Below(page).OfType<CalendarView>().Single().Go(new DateOnly(2026, 7, 3));
            });

            foreach (var (text, colour, top, away) in new[] { ("Shopping\nmilk, eggs, bread", NoteColour.Yellow, false, false), ("Wi-Fi for guests is on the fridge", NoteColour.Blue, true, false), ("Old idea", NoteColour.Pink, false, true) })
            {
                var note = module.Notes!.New(colour)!;
                module.Notes.Write(note.Id, text);
                module.Notes.Flush();
                if (top) module.Notes.SetOnTop(note.Id, true);
                if (away) module.Notes.PutAway(note.Id);
            }

            module.Notes!.Delete(module.Notes.New()!.Id);
            Paint(new PlannerView(module, PlannerTab.Notes), 760, Path.Combine(folder, $"planner-notes-page-{shade}.png"));
            Paint((FrameworkElement)module.CreateSettingsView(), 640, Path.Combine(folder, $"planner-settings-{shade}.png"));

            // The notes themselves, taken out of their windows, which are never shown.
            var wall = new WrapPanel();
            foreach (var colour in Enum.GetValues<NoteColour>())
            {
                var window = new NoteWindow(module.Notes, new Note());
                var text = colour == NoteColour.Green ? string.Join('\n', Enumerable.Range(1, 30).Select(n => $"line {n}")) : $"{NotePaint.Name(colour)} note\n\nCall Asha about Saturday, and ask for the recipe. दूध, अंडे 😀";
                Dress(window, new Note { Colour = colour, Text = text, OnTop = colour == NoteColour.Blue });
                var inside = (FrameworkElement)window.Content;
                window.Content = null;
                wall.Children.Add(new Border { Child = inside, Width = colour == NoteColour.Grey ? 160 : 240, Height = colour == NoteColour.Grey ? 110 : 200, Margin = new Thickness(0, 0, 12, 12) });
                TextElementFont(inside);
            }

            Paint(wall, 760, Path.Combine(folder, $"planner-notes-{shade}.png"));
            module.Stop();
            foreach (var file in Directory.GetFiles(Log.Directory, "*.json*")) File.Delete(file);

            Todo Add(string typed)
            {
                var r = Sentences.Read(typed, clock.UtcNow, clock.Zone, CultureInfo.CurrentCulture)!;
                if (!r.IsCertain) throw new InvalidOperationException($"{typed}: {r.Doubt}");
                return todos.Add(r);
            }

            FrameworkElement Inside(IReadOnlyList<DueTodo> due)
            {
                var window = new DueNotice(module);
                window.Refresh(due);
                var inside = (FrameworkElement)window.Content;
                window.Content = null;
                TextElementFont(inside);
                return inside;
            }
        }

        static void Pick(PlannerView page, int nth) => Below(page).OfType<RadioButton>().ElementAt(nth).IsChecked = true;

        // The window it was in says which letters, and it is not in it any more.
        static void TextElementFont(FrameworkElement of) => System.Windows.Documents.TextElement.SetFontFamily(of, new FontFamily("Segoe UI Variable Text, Segoe UI"));

        // Everything but showing it.
        static void Dress(NoteWindow window, Note note) => window.Draw(note);
    }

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

    // ---- on the real screen, behind everything ----

    /// <summary>Two real notes for a few seconds, under every other window.</summary>
    private static void Notes()
    {
        App();
        var before = GetForegroundWindow();
        var screen = Screens.Primary()!;
        var (one, two) = (new Note { Text = "Harness" }, new Note { Text = "Harness, on a monitor that is not there", Place = new NotePlace("not-there", 5000, 5000, 240, 220) });
        NotesFile.Open().Save(new NoteBook { Notes = [one, two] });
        using var module = new PlannerModule { ShowsNotice = false };
        module.Start();
        Wait(700);

        var windows = WindowsOf(Environment.ProcessId);
        See("two notes are on the desktop", windows.Count == 2, $"{windows.Count}");
        See("both whole and on the main monitor", windows.TrueForAll(w => w.Bounds.FitsInside(screen.WorkArea)), string.Join("; ", windows.Select(w => w.Bounds)));
        See("neither took the keyboard", !windows.Exists(w => w.Handle == GetForegroundWindow()), GetForegroundWindow() == before ? "the window in front did not change" : "the window in front changed, to something else");
        See("neither is on the taskbar or in Alt+Tab", windows.TrueForAll(w => (GetWindowLong(w.Handle, -20) & 0x80) != 0));
        See("nor would fill the screen", windows.TrueForAll(w => (GetWindowLong(w.Handle, -16) & 0x10000) == 0));

        // Under all of them: no window of another program comes after ours, apart from the desktop's own.
        var below = Order().SkipWhile(w => !windows.Exists(o => o.Handle == w.Handle)).Where(w => !windows.Exists(o => o.Handle == w.Handle)).Select(w => w.Class).Distinct().ToList();
        See("both are behind every other window", below.TrueForAll(c => c is "Progman" or "WorkerW"), string.Join(", ", below));

        // Moved as a person would: Windows moves it, and then says that they let go.
        var handle = windows[0].Handle;
        var target = new ScreenRect(screen.WorkArea.Left + 60, screen.WorkArea.Top + 80, screen.WorkArea.Left + 460, screen.WorkArea.Top + 380);
        SetWindowPos(handle, IntPtr.Zero, target.Left, target.Top, target.Width, target.Height, 0x0014);
        Wait(100);
        See("moved by Windows, nothing is written down", !NotesFile.Open().Load()!.Notes.Exists(n => n.Place is { X: < 200, Screen: not "not-there" }));
        SendMessage(handle, 0x0232, 0, 0);
        Wait(100);
        See("let go of by a person, it is", NotesFile.Open().Load()!.Notes.Exists(n => n.Place is { Screen: not "not-there" }), string.Join("; ", NotesFile.Open().Load()!.Notes.Select(n => n.Place)));

        module.Stop();
        Wait(100);
        See("switched off, no window is left", WindowsOf(Environment.ProcessId).Count == 0);
        module.Start();
        Wait(700);
        windows = WindowsOf(Environment.ProcessId);
        See("switched on again, it is where it was left, to the pixel", windows.Exists(w => w.Bounds == target), string.Join("; ", windows.Select(w => w.Bounds)));

        // Windows' own message that the screens have changed, sent to this process alone.
        SetWindowPos(windows.Find(w => w.Bounds == target).Handle, IntPtr.Zero, target.Left + 300, target.Top, 0, 0, 0x0015);
        SendMessage(OwnBroadcastWindow(), 0x007E, 32, 0);
        Wait(1500);
        See("moved by a change of monitors, it goes back by itself", WindowsOf(Environment.ProcessId).Exists(w => w.Bounds == target));
        module.Stop();
    }

    private static void Notice()
    {
        App();
        using var module = new PlannerModule { Bell = new FakeBell() };
        module.Start();
        var before = GetForegroundWindow();
        var soon = DateTime.UtcNow.AddSeconds(2);
        module.Todos!.Add(new Reading("Harness: this goes away by itself", Moments.Today(soon, TimeZoneInfo.Local), new TimeOnly(0, 0), ExactUtc: soon));
        Wait(1500);
        See("not before its time", WindowsOf(Environment.ProcessId).Count == 0);
        Wait(1000);
        var window = WindowsOf(Environment.ProcessId).SingleOrDefault();
        See("two seconds later the notice is there", window.Handle != IntPtr.Zero);
        See("without taking the keyboard", GetForegroundWindow() != window.Handle, GetForegroundWindow() == before ? "the window in front did not change" : "the window in front changed, to something else");
        See("it was on the disk as said by then", TodoFile.Open().Load()!.Items.Single().Said);
        module.Todos.Tick(module.Todos.Book.Items[0].Id);
        Wait(200);
        See("ticked off, it is gone", WindowsOf(Environment.ProcessId).Count == 0);
    }

    private static void Child()
    {
        App();
        NotesFile.Open().Save(new NoteBook { Notes = [new Note { Text = "first" }] });
        var module = new PlannerModule { ShowsNotice = false };
        module.Start();
        Wait(300);
        module.Notes!.Write(module.Notes.Book.Notes[0].Id, "typed and then killed");
        Console.WriteLine(Log.Directory);
        Wait(5000);
    }

    /// <summary>The power goes a second and a half after the last key.</summary>
    private static void Kill()
    {
        using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "child") { RedirectStandardOutput = true, UseShellExecute = false })!;
        var folder = child.StandardOutput.ReadLine()!;
        Thread.Sleep(1500);
        child.Kill();
        child.WaitForExit(3000);
        See("what was typed a second and a half before is on the disk", NotesFile.Parse(File.ReadAllText(Path.Combine(folder, "notes.json"))).Notes[0].Text == "typed and then killed");
        See("and no window is left", WindowsOf(child.Id).Count == 0);
        if (folder.Contains("islet-checks", StringComparison.Ordinal)) Directory.Delete(folder, recursive: true);
    }

    // ---- what it costs ----

    private static double Cpu() => Process.GetCurrentProcess().TotalProcessorTime.TotalMilliseconds;

    private static void Idle()
    {
        App();
        Report("before");
        using var module = new PlannerModule();
        module.Start();
        Wait(500);
        Report("switched on, with nothing in it");
        Measure("  that", 12);
        for (var n = 0; n < 100; n++) module.Todos!.Add(new Reading($"to-do {n}", Moments.Today(DateTime.UtcNow, TimeZoneInfo.Local).AddDays(1 + n), new TimeOnly(9, 0), n % 3 == 0 ? new Repeat(Every.Day) : null));
        Wait(500);
        Report("a hundred to-dos, a third of them every day");
        Measure("  that", 12);
        var began = Stopwatch.GetTimestamp();
        for (var n = 0; n < 200; n++) module.Todos!.Look();
        Console.WriteLine($"  looking for what is due, which happens when an alarm rings: {Stopwatch.GetElapsedTime(began).TotalMicroseconds / 200:0} µs");
        module.Stop();
        Wait(200);
        Measure("switched off", 8);
        Report("switched off");
    }

    private static void Measure(string what, int seconds)
    {
        Wait(1000);
        var before = Cpu();
        Wait(seconds * 1000);
        Console.WriteLine($"  {what}: {Cpu() - before:0} ms of processor in {seconds} s");
    }

    /// <summary>Notes and the page, opened and closed again and again.</summary>
    /// <summary>
    /// The same windows, as often, with nothing of the planner's in them. What this costs is what
    /// WPF costs, and only what <see cref="Memory"/> costs over it is the planner's own.
    /// </summary>
    private static void Plain(int rounds)
    {
        App();
        for (var round = 1; round <= rounds; round++)
        {
            for (var page = 0; page < 9; page++)
            {
                var rows = new StackPanel();
                for (var i = 0; i < 40; i++) rows.Children.Add(new Button { Content = $"row {i}" });
                using var source = new HwndSource(new HwndSourceParameters("page", 800, 1000) { WindowStyle = unchecked((int)0x80000000), PositionX = -30000 }) { RootVisual = new ScrollViewer { Content = rows } };
                Wait(60);
            }

            if (round == 1 || round % (rounds / 4) == 0) Report($"closed, {round} times");
        }
    }

    private static void Memory(int rounds)
    {
        App();
        Report("before");
        for (var round = 1; round <= rounds; round++)
        {
            NotesFile.Open().Save(new NoteBook { Notes = [.. Enumerable.Range(1, 5).Select(n => new Note { Text = $"note {n}" })] });
            var module = new PlannerModule { ShowsNotice = false };
            module.Start();
            Wait(round == 1 ? 500 : 250);
            if (round == 1) Report("with five notes on the desktop");
            foreach (var tab in Enum.GetValues<PlannerTab>())
            {
                using var source = new HwndSource(new HwndSourceParameters("page", 800, 1000) { WindowStyle = unchecked((int)0x80000000), PositionX = -30000 }) { RootVisual = new PlannerView(module, tab) };
                Wait(60);
            }

            if (round == 1) Report("after the page as well");
            module.Stop();
            Wait(150);
            if (round == 1 || round % (rounds / 4) == 0) Report($"closed, {round} times");
        }

        // What one more costs, in a process that has had a window before.
        foreach (var count in new[] { 1, 11, 21 })
        {
            NotesFile.Open().Save(new NoteBook { Notes = [.. Enumerable.Range(1, count).Select(n => new Note { Text = $"note {n}" })] });
            using var module = new PlannerModule { ShowsNotice = false };
            module.Start();
            Wait(700);
            Report($"with {count} on the desktop");
        }

        Wait(200);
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

    /// <summary>The hidden window .NET hears Windows' messages on. This process's own, and no other.</summary>
    private static IntPtr OwnBroadcastWindow()
    {
        var found = IntPtr.Zero;
        WindowProc each = (window, extra) =>
        {
            _ = GetWindowThreadProcessId(window, out var owner);
            if (owner != (uint)Environment.ProcessId) return true;
            var name = new char[256];
            if (!new string(name, 0, GetClassName(window, name, name.Length)).StartsWith(".NET-BroadcastEventWindow", StringComparison.Ordinal)) return true;
            found = window;
            return false;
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

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong(IntPtr window, int index);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial IntPtr SendMessage(IntPtr window, uint message, IntPtr wide, IntPtr low);

    [LibraryImport("user32.dll")]
    private static partial uint GetGuiResources(IntPtr process, uint kind);
}
