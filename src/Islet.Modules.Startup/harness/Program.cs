// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Islet.Modules.Startup.Harness;

/// <summary>
/// The page and the list, outside the Islet host.
///
///   --dump             print every entry with its figures, then exit
///   --shot &lt;path&gt; draw the page off screen, save a picture, and check every
///                      control the keyboard can reach has a name of its own
///   --idle             read once, wait, and show what is still running; with
///                      --nothing, the same without reading, to compare with
///   --light, --height &lt;n&gt;, --tasks (open Windows' own tasks first)
///   --proof add|off|on|show|remove
///                      one harmless Run entry of this program's own, called
///                      IsletStartupProof, switched through the module's real code.
///                      With --link it is a shortcut in the Startup folder instead.
///                      Never touches any other entry.
///   --proof-page       the page's own switch and warning, on an entry like that
/// </summary>
internal static class Program
{
    private const string ProofName = "IsletStartupProof";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        if (Value(args, "--proof") is { } step) return Proof(step, args.Contains("--link"));
        if (args.Contains("--proof-page")) return ProofPage();
        if (args.Contains("--dump")) return Dump();
        if (args.Contains("--idle")) return Idle(read: !args.Contains("--nothing"));
        if (Value(args, "--shot") is { } shot) return Shoot(args, shot);

        Console.Error.WriteLine("one of --dump, --idle, --shot <path>, --proof add|off|on|show|remove");
        return 2;
    }

    /// <summary>
    /// What one look at the page leaves behind, measured on this process: threads by
    /// name, and processor time over five quiet seconds.
    /// </summary>
    private static int Idle(bool read)
    {
        static int Threads()
        {
            using var self = Process.GetCurrentProcess();
            return self.Threads.Count;
        }

        static TimeSpan Used()
        {
            using var self = Process.GetCurrentProcess();
            return self.TotalProcessorTime;
        }

        var before = Threads();
        var start = Used();
        var report = read ? StartupScan.RunAsync(CancellationToken.None).GetAwaiter().GetResult() : null;
        var cost = Used() - start;
        var after = Threads();

        GC.Collect();
        GC.WaitForPendingFinalizers();

        // Long enough for Windows to retire the pool threads it lent.
        Thread.Sleep(TimeSpan.FromSeconds(60));
        var settled = Threads();
        start = Used();
        Thread.Sleep(TimeSpan.FromSeconds(5));

        Console.WriteLine($"one reading: {report?.Took.TotalMilliseconds ?? 0:0} ms by the clock, {cost.TotalMilliseconds:0} ms of processor time");
        Console.WriteLine($"threads: {before} before, {after} straight after, {settled} a minute later");
        Console.WriteLine($"processor time over five quiet seconds: {(Used() - start).TotalMilliseconds:0} ms");
        return 0;
    }

    private static int Dump()
    {
        using var self = Process.GetCurrentProcess();
        var report = StartupScan.RunAsync(CancellationToken.None).GetAwaiter().GetResult();

        Console.WriteLine(StartupWording.Summary(report));
        Console.WriteLine($"signed in {report.SignedInUtc?.ToLocalTime():dd MMM HH:mm:ss}, read in {report.Took.TotalMilliseconds:0} ms, log read: {report.LogWasRead}");
        foreach (var problem in report.Problems) Console.WriteLine($"PROBLEM {problem}");

        Console.WriteLine("\nthe queue, in order");
        foreach (var l in report.Queue)
            Console.WriteLine($"  {l.BeganUtc.ToLocalTime():HH:mm:ss.fff} {l.Took.TotalSeconds,7:0.000} s  pid {l.ProcessId,-6} {StartupWording.NameOf(report, l)}");

        foreach (var group in report.Entries.GroupBy(e => e.Entry.Source))
        {
            Console.WriteLine($"\n{group.Key} ({group.Count()})");
            foreach (var e in StartupView.Sorted(group, StartupOrder.TimeToStart))
            {
                Console.WriteLine($"  [{(e.Entry.IsOn ? "on " : "off")}] {e.Entry.Name}  ({e.Entry.Publisher ?? "-"})  file={e.Entry.Parsed?.Presence.ToString() ?? "-"} caution={e.Entry.Caution} key={e.Entry.Key}");
                if (e.Entry.IsPartOfWindows) continue;
                if (e.Launch is not null) Console.WriteLine($"        {StartupWording.Launch(e)}");
                if (e.Running is { } r)
                    Console.WriteLine($"        cpu {r.Processor.TotalSeconds:0.0} s, private {StartupWording.Bytes(r.PrivateBytes)}, in RAM {StartupWording.Bytes(r.InMemory)}, read {StartupWording.Bytes(r.Read)}, started {r.StartedUtc.ToLocalTime():dd HH:mm:ss}");
                Console.WriteLine($"        {StartupWording.Running(e, report.TakenUtc, report.SignedInUtc)}");
                Console.WriteLine($"        {e.Entry.Command}");
            }
        }

        return 0;
    }

    /// <summary>
    /// The switch, on an entry nobody else owns. The command is where.exe with no
    /// arguments, which prints its usage and ends, in case a sign-in ever finds it.
    /// </summary>
    private static int Proof(string step, bool link)
    {
        var source = link ? StartupSource.UserFolder : StartupSource.UserRun;
        var name = link ? ProofName + ".lnk" : ProofName;
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), ProofName + ".lnk");
        var target = Path.Combine(Environment.SystemDirectory, "where.exe");
        var record = StartupSwitch.RecordKey(source)!;

        switch (step)
        {
            case "add" when link:
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
                dynamic shortcut = shell.CreateShortcut(file);
                shortcut.TargetPath = target;
                shortcut.Arguments = "/?";
                shortcut.Save();
                break;
            }

            case "add":
            {
                using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)!;
                run.SetValue(ProofName, $"\"{target}\" /?");
                break;
            }

            case "on" or "off":
            {
                var entry = new StartupReader().Read(CancellationToken.None)
                    .Single(e => e.Source == source && e.Key == name);
                var result = StartupSwitch.Set(entry, step == "on");
                Console.WriteLine($"{(result.Worked ? "worked" : "FAILED")}: {result.Said}");
                if (!result.Worked) return 1;
                break;
            }

            case "remove":
            {
                if (link) File.Delete(file);
                using (var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)) run?.DeleteValue(ProofName, throwOnMissingValue: false);
                using (var approved = Registry.CurrentUser.OpenSubKey(record, writable: true)) approved?.DeleteValue(name, throwOnMissingValue: false);
                break;
            }
        }

        using var key = Registry.CurrentUser.OpenSubKey(record);
        var bytes = key?.GetValue(name) as byte[];
        var seen = new StartupReader().Read(CancellationToken.None).Find(e => e.Source == source && e.Key == name);
        Console.WriteLine($"{step}: record {(bytes is null ? "none" : Convert.ToHexString(bytes))}, the reader says {(seen is null ? "not registered" : seen.IsOn ? "on" : "off")}");
        return 0;
    }

    /// <summary>
    /// The page's own switch and warning, pressed the way a screen reader presses them,
    /// on a shortcut of this program's own whose name earns the security warning.
    /// </summary>
    private static int ProofPage()
    {
        const string Name = "IsletStartupProof VPN";
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), Name + ".lnk");
        var record = StartupSwitch.RecordKey(StartupSource.UserFolder)!;
        var failed = 0;

        string Record()
        {
            using var key = Registry.CurrentUser.OpenSubKey(record);
            return key?.GetValue(Name + ".lnk") is byte[] bytes ? Convert.ToHexString(bytes)[..8] : "none";
        }

        void Expect(string what, bool good)
        {
            if (!good) failed++;
            Console.WriteLine($"{(good ? "ok    " : "FAILED")} {what} (record {Record()})");
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadTheme(app, false);

        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            dynamic shortcut = shell.CreateShortcut(file);
            shortcut.TargetPath = Path.Combine(Environment.SystemDirectory, "where.exe");
            shortcut.Arguments = "/?";
            shortcut.Save();

            var view = (StartupView)new StartupModule().CreateWorkspaceView();
            var window = new Window { Width = 860, Height = 900, Left = -20000, ShowActivated = false, ShowInTaskbar = false, Content = view };
            window.Show();

            T Named<T>(string name) where T : Control => Descendants(view).OfType<T>().Single(c => AutomationProperties.GetName(c) == name);
            static void Toggle(CheckBox box) => ((System.Windows.Automation.Provider.IToggleProvider)new CheckBoxAutomationPeer(box)).Toggle();
            static void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

            var waited = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += (_, _) =>
            {
                if (!view.IsReady && waited++ < 200) return;
                timer.Stop();
                try
                {
                    var toggle = Named<CheckBox>($"Start {Name} when I sign in, from the Startup folder");
                    Expect("starts on", toggle.IsChecked == true && Record() == "none");

                    Toggle(toggle);
                    window.UpdateLayout();
                    Expect("asks first, and has changed nothing", toggle.IsChecked == true && Record() == "none");
                    Expect("the safe answer has the focus", Named<Button>($"Keep {Name} on") is { } keep
                        && ReferenceEquals(System.Windows.Input.FocusManager.GetFocusedElement(window), keep));

                    Press(Named<Button>($"Keep {Name} on"));
                    Expect("kept on", toggle.IsChecked == true && Record() == "none");

                    Toggle(toggle);
                    window.UpdateLayout();
                    Press(Named<Button>($"Switch {Name} off anyway"));
                    Expect("switched off", toggle.IsChecked == false && Record() == "03000000");

                    Toggle(toggle);
                    Expect("switched on again without asking", toggle.IsChecked == true && Record() == "02000000");
                }
                catch (InvalidOperationException ex)
                {
                    Expect(ex.Message, false);
                }
                finally
                {
                    app.Shutdown();
                }
            };
            timer.Start();
            app.Run();
        }
        finally
        {
            File.Delete(file);
            using var approved = Registry.CurrentUser.OpenSubKey(record, writable: true);
            approved?.DeleteValue(Name + ".lnk", throwOnMissingValue: false);
        }

        return failed == 0 ? 0 : 1;
    }

    // ---- the page ------------------------------------------------------------

    private static int Shoot(string[] args, string path)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadTheme(app, args.Contains("--light"));

        var view = (StartupView)new StartupModule().CreateWorkspaceView();
        var frame = new Border { Padding = new Thickness(22), Child = view };
        frame.SetResourceReference(Border.BackgroundProperty, "Bg");

        // Off every screen and never activated: somebody is using this computer.
        var window = new Window
        {
            Title = "Islet — At sign-in (harness)",
            Width = 860,
            Height = int.TryParse(Value(args, "--height"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var tall) ? tall : 1100,
            Left = -20000,
            Top = 0,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            Content = frame,
        };
        window.Show();

        var failed = 0;
        var waited = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) =>
        {
            if (!view.IsReady && waited++ < 200) return;
            timer.Stop();

            if (args.Contains("--tasks"))
            {
                foreach (var button in Descendants(view).OfType<Button>().Where(b => (b.Content as string) == "Show them").ToList())
                    button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                window.UpdateLayout();
            }

            failed = view.IsReady ? CheckNames(view) : 1;
            Save(window, path);
            app.Shutdown();
        };
        timer.Start();
        app.Run();
        return failed == 0 ? 0 : 1;
    }

    private static int CheckNames(DependencyObject root)
    {
        var names = new Dictionary<string, int>();
        var bad = 0;

        foreach (var control in Descendants(root).OfType<Control>().Where(c => c.Focusable && c.IsTabStop && c.IsVisible))
        {
            var name = UIElementAutomationPeer.CreatePeerForElement(control)?.GetName() ?? "";
            if (!name.Any(char.IsLetter))
            {
                bad++;
                Console.WriteLine($"NO NAME  {control.GetType().Name}");
            }

            names[name] = names.GetValueOrDefault(name) + 1;
        }

        foreach (var (name, count) in names.Where(n => n.Value > 1))
        {
            bad++;
            Console.WriteLine($"SAID {count} TIMES  {name}");
        }

        Console.WriteLine($"{names.Values.Sum()} controls the keyboard can reach, {bad} badly named");
        return bad;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var deeper in Descendants(child)) yield return deeper;
        }
    }

    private static void Save(Window window, string path)
    {
        var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
        Console.WriteLine($"wrote {path}");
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

    private static string? Value(string[] args, string name)
    {
        var at = Array.IndexOf(args, name);
        return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
    }
}
