// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Layouts.Harness;

/// <summary>
/// The parts of window layouts that only a real desktop can answer: whether a window
/// put back lands on the same pixel, whether maximised and minimised windows come back
/// right, what Windows says about a window it will not let us move, and what following
/// the monitors costs.
///
/// <para>Modes: <c>arrange</c> and <c>refuse</c> are the two halves of the checks. Each
/// opens windows of its own and sees no others, so they can run side by side, which is
/// what run-live-checks.ps1 does, and <c>sets</c> as well. <c>shot &lt;folder&gt;</c> draws the settings page
/// to a file. <c>time</c> reads the whole desktop's windows, changes nothing, prints
/// counts and milliseconds only. The rest are used by the checks on copies of this
/// program.</para>
/// </summary>
internal static class Program
{
    private static readonly List<Process> Mine = [];
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        switch (args.FirstOrDefault())
        {
            case "window": return ShowWindow(args);
            case "nudge": return Nudge(args);
            case "shot": return Shot(args[1]);
            case "time": return Time();
            case null when Path.GetFileNameWithoutExtension(Environment.ProcessPath)!.StartsWith(Pretend, StringComparison.Ordinal):
                return ShowWindow(["window", Path.GetFileNameWithoutExtension(Environment.ProcessPath)!, "40", "40", "420", "260"]);
        }

        try
        {
            switch (args.FirstOrDefault())
            {
                case "arrange": Arrange().GetAwaiter().GetResult(); break;
                case "refuse": Refuse().GetAwaiter().GetResult(); break;
                case "sets": OpenSets().GetAwaiter().GetResult(); break;
                default:
                    Console.WriteLine("arrange | refuse | sets | shot <folder> | time");
                    return 2;
            }
        }
        finally
        {
            foreach (var process in Mine)
            {
                try { process.Kill(); }
                catch (InvalidOperationException) { }
                process.Dispose();
            }
        }

        Console.WriteLine();
        Console.WriteLine($"{_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    // ---- a window to push about ----

    /// <summary>window title left top width height [fixed|stubborn|stuck]</summary>
    private static int ShowWindow(string[] args)
    {
        int N(int i) => int.Parse(args[i], CultureInfo.InvariantCulture);

        var window = new Window
        {
            Title = args[1],
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = N(2), Top = N(3), Width = N(4), Height = N(5),

            // It must not take the keyboard from whoever is using this machine.
            ShowActivated = false,
            Content = new TextBlock { Text = "An Islet check opened this window and will close it.", Margin = new Thickness(16) },
        };

        var how = args.ElementAtOrDefault(6);
        if (how == "fixed") window.ResizeMode = ResizeMode.CanMinimize;
        if (how == "stubborn") (window.MinWidth, window.MinHeight) = (N(4), N(5));
        if (how == "stuck")
        {
            // Long enough to look hung, short enough to be gone if this is ever orphaned.
            window.ContentRendered += (_, _) => window.Dispatcher.BeginInvoke(
                DispatcherPriority.ApplicationIdle, () => Thread.Sleep(TimeSpan.FromSeconds(60)));
        }

        // Never outlives the checks by much, whatever happens to them.
        var limit = new DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };
        limit.Tick += (_, _) => window.Close();
        limit.Start();

        return new Application().Run(window);
    }

    private static Process Open(string title, int left, int top, int width, int height, string how = "")
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        foreach (var arg in new[] { "window", title, Text(left), Text(top), Text(width), Text(height), how })
            start.ArgumentList.Add(arg);

        var process = Process.Start(start)!;
        Mine.Add(process);
        return process;
    }

    private static void NothingToOpen(ProcessStartInfo _) => throw new InvalidOperationException("This check opens nothing.");

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static Desktop OnlyMine()
    {
        var ids = Mine.Select(p => (uint)p.Id).ToHashSet();
        return new Desktop(ids.Contains);
    }

    private static IReadOnlyList<OpenWindow> WaitFor(int count)
    {
        for (var i = 0; i < 100; i++)
        {
            Thread.Sleep(100);
            var windows = OnlyMine().Windows();
            if (windows.Count == count) { Thread.Sleep(400); return OnlyMine().Windows(); }
        }

        throw new InvalidOperationException($"{count} windows were expected and did not appear.");
    }

    private static void MoveRaw(IntPtr hwnd, int x, int y, int width, int height)
    {
        const uint NoZOrderNoActivate = 0x0014;
        _ = SetWindowPos(hwnd, IntPtr.Zero, x, y, width, height, NoZOrderNoActivate);
    }

    // ---- the checks ----

    private static async Task Arrange()
    {
        var screens = Screens.All();
        Console.WriteLine($"{screens.Count} monitor(s): " + string.Join("; ", screens.Select(s =>
            $"{s.Bounds.Width}x{s.Bounds.Height} at {s.Scale:0.00}, work area {s.WorkArea}")));
        var work = Screens.Primary()!.WorkArea;

        Open("layouts check A", 60, 60, 500, 360);
        Open("layouts check B", 620, 80, 520, 380);
        Open("layouts check C", 200, 200, 480, 340);
        Open("layouts check D", 260, 240, 480, 340);
        Open("layouts check E", 320, 280, 420, 300, "fixed");
        WaitFor(5);

        var desktop = OnlyMine();

        // B flush with the left of the screen, its invisible border past the edge.
        var border = Now("B").Border;
        Console.WriteLine($"invisible border measured: {border}");
        var flush = border.Around(new ScreenRect(work.Left, work.Top, work.Left + work.Width / 2, work.Bottom));
        MoveRaw(Handle("B"), flush.Left, flush.Top, flush.Width, flush.Height);
        var cNormal = Now("C").Bounds;
        var dNormal = Now("D").Bounds;
        _ = ShowWindowAsync(Handle("C"), 3);
        _ = ShowWindowAsync(Handle("D"), 7);
        Thread.Sleep(700);

        Check("a maximised window reads as one, with the size it goes back to",
            Now("C").Shown == ShownAs.Maximised && Now("C").Bounds == cNormal);
        Check("so does a minimised one", Now("D").Shown == ShownAs.Minimised && Now("D").Bounds == dNormal);
        Check("one that cannot be resized reads as such", !Now("E").Resizable && Now("A").Resizable);

        // ---- save, move, restore ----
        var module = new LayoutsModule(desktop, new Launcher(NothingToOpen));
        Console.WriteLine("  " + await module.SaveAsync("Check"));
        var id = module.Layouts.Single().Id;
        var saved = desktop.Windows().ToDictionary(w => w.Title, w => (w.Facts.Bounds, w.Facts.Shown));
        var order = desktop.Windows().Where(w => w.Facts.Shown != ShownAs.Minimised).Select(w => w.Title).ToList();

        Scatter();
        var scattered = desktop.Windows().ToDictionary(w => w.Title, w => (w.Facts.Bounds, w.Facts.Shown));
        Check("moving them really moved every one", saved.All(s => scattered[s.Key] != s.Value));

        Console.WriteLine("  " + await module.RestoreAsync(id));
        Thread.Sleep(500);
        Same("after restoring", saved);
        Check("in the same stacking order", OnlyMine().Windows().Where(w => w.Facts.Shown != ShownAs.Minimised)
            .Select(w => w.Title).SequenceEqual(order));

        Console.WriteLine("  " + await module.UndoAsync());
        Thread.Sleep(500);
        Same("after undoing that", scattered);

        await module.RestoreAsync(id);
        Thread.Sleep(300);
        for (var i = 0; i < 5; i++) { Scatter(); await module.RestoreAsync(id); }
        Thread.Sleep(500);
        Same("after five more rounds, with no creep", saved);

        // ---- the same programs, started again ----
        foreach (var process in Mine.ToList()) { process.Kill(); process.WaitForExit(); }
        Mine.Clear();
        Open("layouts check B", 700, 500, 400, 300);
        Open("layouts check A", 100, 500, 400, 300);
        WaitFor(2);
        module = new LayoutsModule(OnlyMine(), new Launcher(NothingToOpen));
        Console.WriteLine("  " + await module.RestoreAsync(id));
        Thread.Sleep(500);
        Check("closed and opened again, two windows of one program find their own places",
            Now("A").Bounds == saved["layouts check A"].Bounds && Now("B").Bounds == saved["layouts check B"].Bounds);

        void Scatter()
        {
            foreach (var window in OnlyMine().Windows())
            {
                _ = ShowWindowAsync(window.Handle, 4);
                Thread.Sleep(120);
                var n = window.Title[^1] - 'A';
                MoveRaw(window.Handle, 150 + n * 70, 90 + n * 50, 640, 420);
            }

            _ = ShowWindowAsync(Handle("A"), 7);
            Thread.Sleep(300);
        }

        void Same(string when, Dictionary<string, (ScreenRect Bounds, ShownAs Shown)> wanted)
        {
            var now = OnlyMine().Windows().ToDictionary(w => w.Title, w => (w.Facts.Bounds, w.Facts.Shown));
            foreach (var (title, was) in wanted)
                Check($"{when}, {title[^1]} is {was.Shown} at {was.Bounds}" + (now[title] == was ? "" : $" BUT IS {now[title]}"), now[title] == was);
        }
    }

    private static IntPtr Handle(string which) => One(which).Handle;

    private static SavedWindow Now(string which) => One(which).Facts;

    private static OpenWindow One(string which) =>
        OnlyMine().Windows().Single(w => w.Title.EndsWith(which, StringComparison.Ordinal));

    private static async Task Refuse()
    {
        var work = Screens.Primary()!.WorkArea;

        // All at once: starting them one after another is most of what this waits for.
        Open("layouts check A", 100, 500, 400, 300);
        Open("layouts check B", 700, 500, 400, 300);
        Open("layouts check S", 100, 100, 900, 600, "stubborn");
        Open("layouts check H", 300, 300, 400, 300, "stuck");
        WaitFor(4);
        var stuckSince = Stopwatch.StartNew();
        var watcher = CheckWatcher();

        // ---- a monitor that is not here ----
        var a = OnlyMine().Windows().Single(w => w.Title.EndsWith('A'));
        var away = new SavedScreen(@"\\?\DISPLAY#XYZ0001#1&2#{x}", new(1920, 0, 5760, 2160), new(1920, 0, 5760, 2112), 2.0, false);
        var onAway = new SavedLayout
        {
            Salt = "s", Screens = [away],
            Windows = [a.Facts with { ScreenId = away.Id, Bounds = new(4200, 1200, 5700, 2100), Border = new(13, 0, 13, 13) }],
        };
        await Arranger.RestoreAsync(OnlyMine(), onAway, false, false, TimeSpan.Zero, 0);
        Thread.Sleep(300);
        var landed = Now("A");
        Check("a window saved on an absent 200% monitor lands wholly on this one",
            landed.Border.Inside(landed.Bounds).FitsInside(work));
        Console.WriteLine($"        saved 1500x900 at 2.00, now {landed.Bounds}");

        // ---- windows that will not do as they are told ----
        var s = OnlyMine().Windows().Single(w => w.Title.EndsWith('S'));
        var small = new SavedLayout
        {
            Salt = "s", Screens = OnlyMine().Screens(),
            Windows = [s.Facts with { Bounds = new(work.Right - 300, work.Bottom - 200, work.Right, work.Bottom) }],
        };
        await Arranger.RestoreAsync(OnlyMine(), small, false, false, TimeSpan.Zero, 0);
        Thread.Sleep(300);
        var held = Now("S");
        Check("one that refuses to be that small is still kept on the screen",
            held.Bounds.Width > 300 && held.Border.Inside(held.Bounds).FitsInside(work));

        // Windows calls a window hung after five seconds of silence.
        CheckLowRights();
        var wait = TimeSpan.FromSeconds(6) - stuckSince.Elapsed;
        if (wait > TimeSpan.Zero) await Task.Delay(wait);
        var h = OnlyMine().Windows().Single(w => w.Title.EndsWith('H'));
        var watch = Stopwatch.StartNew();
        var place = new Placement(new(10, 10, 410, 310), h.Facts.Border, OnlyMine().Screens()[0]);
        var answer = OnlyMine().Move(h, h.Facts with { Bounds = place.Bounds }, place);
        Check($"one that is not responding is left alone, in {watch.ElapsedMilliseconds} ms", answer == MoveResult.NotResponding);

        await watcher;

    }

    // ---- a window belonging to a program with more rights ----

    /// <summary>
    /// Starting something as administrator would put a consent prompt in front of
    /// whoever is using this machine. The rule that protects its windows is wider than
    /// that, though: no program may move a window of one with a higher integrity level.
    /// So a copy of this program is marked low, and asks to move one of ours, which is
    /// ordinary. To Windows it is the same question.
    /// </summary>
    private static void CheckLowRights()
    {
        var here = AppContext.BaseDirectory;
        var low = Path.Combine(Path.GetTempPath(), "islet-layouts-low-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(low);

        try
        {
            foreach (var file in Directory.EnumerateFiles(here)) File.Copy(file, Path.Combine(low, Path.GetFileName(file)));
            var exe = Path.Combine(low, Path.GetFileName(Environment.ProcessPath!));

            using (var icacls = Process.Start(new ProcessStartInfo("icacls", $"\"{exe}\" /setintegritylevel low")
                   { UseShellExecute = false, RedirectStandardOutput = true })!)
            {
                icacls.WaitForExit();
            }

            var target = OnlyMine().Windows().Single(w => w.Title.EndsWith('B'));
            using var process = Process.Start(new ProcessStartInfo(exe)
            {
                UseShellExecute = false, RedirectStandardOutput = true,
                ArgumentList = { "nudge", target.Handle.ToInt64().ToString(CultureInfo.InvariantCulture) },
            })!;

            var said = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(20000)) process.Kill();

            Check("a window of a program with more rights is reported as that: " + said.Result.Trim(),
                said.Result.Contains(nameof(MoveResult.NeedsAdministrator), StringComparison.Ordinal));
            Check("and has not moved", OnlyMine().Windows().Single(w => w.Handle == target.Handle).Facts.Bounds == target.Facts.Bounds);
        }
        finally
        {
            try { Directory.Delete(low, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Console.WriteLine("  left behind: " + low); }
        }
    }

    private static int Nudge(string[] args)
    {
        var hwnd = new IntPtr(long.Parse(args[1], CultureInfo.InvariantCulture));
        var screen = SavedScreen.Attached()[0];
        var wanted = new SavedWindow { ScreenId = screen.Id };
        var results = new List<string>();

        foreach (var shown in new[] { ShownAs.Normal, ShownAs.Maximised, ShownAs.Minimised })
        {
            var window = new OpenWindow { Handle = hwnd, Title = "", Facts = wanted };
            results.Add(new Desktop().Move(window, wanted with { Shown = shown }, new Placement(new(5, 5, 505, 405), default, screen)).ToString());
        }

        // The question the module never gets as far as asking, so that the answer is on record.
        var moved = SetWindowPos(hwnd, IntPtr.Zero, 5, 5, 500, 400, 0x0014);
        Console.WriteLine($"{string.Join(", ", results)}; SetWindowPos {moved}, error {Marshal.GetLastPInvokeError()}");
        return 0;
    }

    // ---- following the monitors ----

    private static async Task CheckWatcher()
    {
        var done = new TaskCompletionSource();
        var records = 0;
        var puts = 0;
        List<SavedLayout> sets = [];

        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            var desktop = OnlyMine();

            using var watcher = new MonitorWatcher(sets,
                () => { records++; return Task.Run(() => Arranger.Capture(desktop, "", "", DateTime.UtcNow)); },
                layout => { puts++; return Task.CompletedTask; },
                () => { });

            var stop = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            stop.Tick += (_, _) => dispatcher.InvokeShutdown();
            stop.Start();
            Dispatcher.Run();
            done.SetResult();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task;

        Check($"with the monitors followed, the windows are recorded ({records} time(s) in 8 s) and none is moved",
            records >= 1 && puts == 0 && sets.Count == 1 && sets[0].Windows.Count > 0);
    }

    private static int Time()
    {
        var desktop = new Desktop();
        for (var i = 0; i < 6; i++)
        {
            var watch = Stopwatch.StartNew();
            var windows = desktop.Windows();
            Console.WriteLine($"{windows.Count} windows, {windows.Count(w => w.Facts.AppId.Length > 0)} with an application id, {watch.Elapsed.TotalMilliseconds:0.0} ms");
        }

        return 0;
    }

    // ---- sets ----

    /// <summary>
    /// What the pretend programs are called. They are copies of this one, which opens a
    /// window when it finds itself under such a name: a set cannot pass it arguments.
    /// </summary>
    private const string Pretend = "IsletPretend";

    /// <summary>The real launcher and the real desktop, which sees the pretend programs' windows and no others.</summary>
    private static async Task OpenSets()
    {
        string Copy(string name)
        {
            var path = Path.Combine(AppContext.BaseDirectory, Pretend + name + ".exe");
            File.Copy(Environment.ProcessPath!, path, overwrite: true);
            return path;
        }

        string mail = Copy("Mail"), chat = Copy("Chat");
        static Process[] Running(string name) => Process.GetProcessesByName(Pretend + name);

        var desktop = new Desktop(id =>
        {
            try
            {
                using var process = Process.GetProcessById((int)id);
                return process.ProcessName.StartsWith(Pretend, StringComparison.Ordinal);
            }
            catch (ArgumentException)
            {
                return false;
            }
        });

        try
        {
            var module = new LayoutsModule(desktop, new Launcher());
            module.AddSet("Work");
            var id = module.Sets[0].Id;
            module.AddItem(id, SetItems.File(mail));
            module.AddItem(id, SetItems.File(chat));

            Check("adding things starts nothing", Running("Mail").Length + Running("Chat").Length == 0);
            var said = await module.OpenSetAsync(id);
            Check("both start: " + said, said == $"Opened {Pretend}Mail.exe and {Pretend}Chat.exe.");
            Check("one of each", Running("Mail").Length == 1 && Running("Chat").Length == 1);

            OpenWindow WindowOf(string name) => desktop.Windows().Single(w => w.Title == Pretend + name);
            MoveRaw(WindowOf("Mail").Handle, 60, 80, 700, 500);
            MoveRaw(WindowOf("Chat").Handle, 800, 120, 640, 420);
            await Task.Delay(300);
            var wanted = (Mail: WindowOf("Mail").Facts.Bounds, Chat: WindowOf("Chat").Facts.Bounds);
            await module.SaveAsync("Desk");
            module.SetLayoutOf(id, module.Layouts[0].Id);

            foreach (var process in Running("Mail")) process.Kill();
            await Task.Delay(500);
            var regedit = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "regedit.exe");
            var before = Process.GetProcessesByName("regedit").Length;
            module.AddItem(id, SetItems.File(regedit));
            module.AddItem(id, SetItems.File(@"C:\Islet check\not there.txt"));
            module.MoveItem(id, 2, -1);
            module.MoveItem(id, 1, -1);

            said = await module.OpenSetAsync(id);
            Check("only the missing one starts: " + said, said.Contains($"Opened {Pretend}Mail.exe.", StringComparison.Ordinal) &&
                said.Contains($"Already open: {Pretend}Chat.exe.", StringComparison.Ordinal) && Running("Chat").Length == 1);
            Check("the other two are named, and neither stopped it", said.Contains("Could not open regedit.exe, because it asks to run as administrator", StringComparison.Ordinal) &&
                said.Contains("Could not open not there.txt, because it is no longer there.", StringComparison.Ordinal));
            Check("nothing asked for administrator", Process.GetProcessesByName("regedit").Length == before && Process.GetProcessesByName("consent").Length == 0);
            Check("and both windows are where the layout has them",
                WindowOf("Mail").Facts.Bounds == wanted.Mail && WindowOf("Chat").Facts.Bounds == wanted.Chat);

            said = await module.OpenSetAsync(id);
            Check("a second time starts nothing", !said.Contains("Opened", StringComparison.Ordinal) && Running("Mail").Length == 1 && Running("Chat").Length == 1);

            // Read, and nothing done with it. Counts only: what is installed here is nobody's business.
            var launcher = new Launcher();
            var watch = Stopwatch.StartNew();
            var apps = launcher.Apps();
            Console.WriteLine($"        {apps.Count} apps in the Start menu, {watch.ElapsedMilliseconds} ms; {launcher.OpenFolders().Count} folders open; " +
                              $"{launcher.FreeMemory() / 1024 / 1024} MB free");
            Check("the Start menu's list can be read", apps.Count > 10 && apps.All(a => a.Id.Length > 0 && a.Name.Length > 0));
            Check("and has File Explorer in it", apps.Any(a => a.Id == "Microsoft.Windows.Explorer"));
        }
        finally
        {
            foreach (var process in Running("Mail").Concat(Running("Chat"))) process.Kill();
            await Task.Delay(300);
            File.Delete(mail);
            File.Delete(chat);
        }
    }

    // ---- the page ----

    private static int Shot(string folder)
    {
        Directory.CreateDirectory(folder);
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        foreach (var (theme, editing) in new[] { ("Dark", false), ("Light", false), ("Dark", true), ("Light", true) })
        {
            Application.Current.Resources.MergedDictionaries.Clear();
            foreach (var file in new[] { $"Theme.{theme}.xaml", "Theme.xaml" })
            {
                using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, file));
                Application.Current.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(stream));
            }

            var screen = SavedScreen.Attached()[0];
            var window = new SavedWindow { ScreenId = screen.Id };
            var store = new LayoutStore
            {
                FollowMonitors = true,
                Layouts =
                [
                    new() { Id = "a", Name = "Writing", SavedUtc = DateTime.UtcNow, Screens = [screen], Windows = [window, window, window] },
                    new() { Id = "b", Name = "Desk with both screens", SavedUtc = DateTime.UtcNow.AddDays(-9), Screens = [screen, screen], Windows = [window, window, window, window, window, window] },
                ],
            };
            store.Save();

            var sets = new SetStore
            {
                Sets =
                [
                    new()
                    {
                        Id = "w", Name = "Work", LayoutId = "a",
                        Items =
                        [
                            new() { Kind = SetItemKind.App, Target = "Example.Mail!App", AppName = "Mail" },
                            SetItems.File(@"C:\Work\Plan 2026.docx"), SetItems.Folder(@"C:\Work\Reports"), SetItems.Address("calendar.example.com/week")!,
                        ],
                    },
                    new() { Id = "e", Name = "Evening", Items = [SetItems.Address("example.com")!, new() { Kind = SetItemKind.App, Target = "Example.Music!App", AppName = "Music" }] },
                ],
            };
            foreach (var set in sets.Sets) sets.MarkSeen(set);
            sets.Sets.Add(new() { Id = "o", Name = "From the old laptop", Items = [new() { Kind = SetItemKind.App, Target = "Example.Notes!App", AppName = "Notes" }, SetItems.File(@"D:\Tools\timer.exe")] });
            sets.Save();

            var module = new LayoutsModule(OnlyMine(), new Launcher(NothingToOpen));
            module.Delete("a");
            var page = new Border { Padding = new Thickness(24), Child = (UIElement)module.CreateSettingsView(), Width = 760 };
            _ = module.UndoAsync();
            page.SetResourceReference(Border.BackgroundProperty, "Bg");
            if (editing) Press(page, "Edit the set Work");
            page.Measure(new Size(760, double.PositiveInfinity));
            page.Arrange(new Rect(page.DesiredSize));
            page.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

            var picture = new RenderTargetBitmap((int)page.ActualWidth, (int)page.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            picture.Render(page);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(picture));
            using var output = File.Create(Path.Combine(folder, $"layouts-{theme}{(editing ? "-editing" : "")}.png"));
            encoder.Save(output);
        }

        return 0;
    }

    private static void Press(FrameworkElement page, string name)
    {
        page.Measure(new Size(760, double.PositiveInfinity));
        page.Arrange(new Rect(page.DesiredSize));
        page.UpdateLayout();
        Under(page).OfType<Button>().Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == name)
            .RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

        static IEnumerable<DependencyObject> Under(DependencyObject root)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                yield return child;
                foreach (var below in Under(child)) yield return below;
            }
        }
    }

    private static void Check(string what, bool ok)
    {
        if (ok) _passed++;
        else _failed++;
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}");
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
}
