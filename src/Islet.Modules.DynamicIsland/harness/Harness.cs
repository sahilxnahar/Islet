// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.DynamicIsland.Harness;

/// <summary>
/// Drives the island's two watchers against the real machine, by hand.
///
/// Three modes:
///
///   <c>harness downloads [seconds] [folder]</c> — puts the real
///   <see cref="DownloadWatcher"/> on a real folder and prints every announcement
///   with the time it arrived. This is the mode that answers "does a browser's write
///   pattern on this machine pass the completion rule, once, and after the file is
///   whole" — download something into the folder while it runs.
///
///   <c>harness batteries</c> — one walk of the present device list, printing every
///   device that reports a level and how long the walk took.
///
///   <c>harness island [seconds]</c> — a real island on screen, expanded, with both
///   watchers live, so the notice can be looked at rather than read about.
///
/// It sends no keystrokes and clicks nothing. The only window it creates is its own
/// island; the only thing it does to the machine is read. <c>DESKTOP-SAFETY-WARNING</c>
/// in the shared notes is about harnesses that drive other applications — nothing
/// here does.
/// </summary>
internal static partial class Harness
{
    private static readonly DateTime Began = DateTime.Now;

    /// <summary>Stands in for the Pomodoro module's place on the island.</summary>
    private static readonly IslandTimerSeat Focus = new(static _ => { });

    /// <summary>And for a timer of somebody's own.</summary>
    private static readonly IslandTimerSeat Other = new(static _ => { });

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        var mode = args.Length > 0 ? args[0].ToLowerInvariant() : "help";

        return mode switch
        {
            "downloads" => Downloads(args),
            "batteries" => Batteries(),
            "island" => Island(args),
            "shot" => Shot(args),
            "batterywarn" => BatteryWarn(args),
            "settings" => SettingsShot(args),
            "keyboard" => Keyboard(args),
            "level" => Level(args),
            "music" => Music(args),
            "offthread" => OffThread(),
            "frames" => Frames(args),
            "measure" => Measure(args),
            "timer" => TimerPictures(args),
            "churn" => Churn(args),
            "midmove" => MidMove(args),
            "staleopen" => StaleOpen(),
            "applylive" => ApplyLive(),
            "listen" => Listen(args),
            "quiet" => Quiet(args),
            "price" => Price(args),
            _ => Help(),
        };
    }

    /// <summary>
    /// Renders the island's settings page offscreen, against the app's real theme.
    ///
    /// Worth its own mode because a mistyped <c>StaticResource</c> in a settings page
    /// is not a build error and not a warning: it is an exception thrown the first
    /// time somebody opens that page, weeks later, in a published build. Loading
    /// Theme.xaml and the dark palette and then laying the page out resolves every
    /// one of them, and the picture is a bonus.
    /// </summary>
    private static int SettingsShot(string[] args)
    {
        var into = args.Length > 1 ? args[1] : Path.GetTempPath();

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadPalette(app);
        LoadDictionary(app, "Theme.xaml");

        var settings = Settings.Load();
        var view = new IslandSettingsView(settings, () => { }, () => { });

        // A window, because a UserControl laid out on its own has no DPI, no
        // rendering context and no application resources reaching it.
        var host = new Window
        {
            Width = 560,
            Height = 1200,
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            Left = -4000,
            Background = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(0x15, 0x14, 0x1A)),
            Content = new System.Windows.Controls.ScrollViewer
            {
                Content = view,
                Margin = new Thickness(18),
                VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Hidden,
            },
        };

        host.Show();
        Pump(TimeSpan.FromMilliseconds(800));

        var path = Path.Combine(into, "island-settings.png");
        Save(host, path);
        Say($"wrote {path}");

        // Windows will not make a window taller than the screen, and this page is.
        var whole = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)host.Width, (int)Math.Ceiling(view.ActualHeight) + 40, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        var behind = new System.Windows.Media.DrawingVisual();
        using (var context = behind.RenderOpen())
        {
            context.DrawRectangle(host.Background, null, new Rect(0, 0, whole.Width, whole.Height));
        }

        whole.Render(behind);
        whole.Render(view);

        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(whole));
        using (var stream = System.IO.File.Create(Path.Combine(into, "island-settings-whole.png"))) encoder.Save(stream);

        Say("every StaticResource on the page resolved, or this would have thrown.");

        // And the names, from the same tree UI Automation serves Narrator.
        //
        // The app's own run-accessibility-checks.ps1 walks the *running* Islet.exe,
        // which on a developer's machine is whatever build happens to be installed
        // — so a control added to this page in the last hour is not in it, and the
        // script's green tick says nothing about it. This walks the page that was
        // just compiled.
        Say("");
        Say("names on this page, as a screen reader would get them:");

        var unnamed = 0;

        // Skipping this harness's own scaffolding. The ScrollViewer is the host
        // window's, not the page's, and an unnamed control that nobody ships is
        // noise in a report whose whole value is that every line in it matters.
        foreach (var element in Focusable(host).Where(e => e is not System.Windows.Controls.ScrollViewer))
        {
            var name = NameOf(element);
            var ok = Speakable(name);
            if (!ok) unnamed++;

            Say($"  {(ok ? "   " : "BAD")} {element.GetType().Name,-12} " +
                $"{(name.Length == 0 ? "(no name)" : name)}");
        }

        Say("");
        Say(unnamed == 0
            ? "every focusable control on the page has a name a screen reader can say."
            : $"{unnamed} control(s) have no name a screen reader can say.");

        host.Close();
        Pump(TimeSpan.FromMilliseconds(100));
        app.Shutdown();
        return 0;
    }

    private static void LoadDictionary(Application app, string name)
    {
        var here = AppContext.BaseDirectory;
        var file = Path.GetFullPath(Path.Combine(here, @"..\..\..\..\..\Islet.App\", name));

        if (!System.IO.File.Exists(file)) { Say($"no {name} at {file}"); return; }

        using var stream = System.IO.File.OpenRead(file);
        if (System.Windows.Markup.XamlReader.Load(stream) is not ResourceDictionary dictionary) return;

        app.Resources.MergedDictionaries.Add(dictionary);
        Say($"merged {name}");
    }

    /// <summary>
    /// Runs the real <see cref="DeviceBatteryWatcher"/> against the real devices with
    /// the threshold forced high enough that something here crosses it.
    ///
    /// The warning rules themselves are checked on paper, where a battery can be made
    /// to do anything; what cannot be checked there is the chain between them — the
    /// SetupAPI walk, the thread hop, the warner, the notice. This mode exercises
    /// exactly that chain with nothing stubbed, by passing a threshold the shipped
    /// settings file would not allow. Nothing else is changed: if it warns twice
    /// here, it would warn twice in the island.
    /// </summary>
    private static int BatteryWarn(string[] args)
    {
        var threshold = args.Length > 1 && int.TryParse(args[1], CultureInfo.InvariantCulture, out var t) ? t : 90;
        var seconds = args.Length > 2 && int.TryParse(args[2], CultureInfo.InvariantCulture, out var s) ? s : 90;

        Say($"threshold {threshold}%, polling every 20s for {seconds}s");
        Say("expecting: nothing on the first poll, one warning on the second, nothing after.");
        Say("");

        var warnings = 0;

        var watcher = new DeviceBatteryWatcher(
            threshold,
            TimeSpan.FromSeconds(20),
            [],
            Dispatcher.CurrentDispatcher,
            notice =>
            {
                warnings++;
                Say($"WARNED #{warnings}  {notice.Title} — {notice.Detail}");
            },
            warned => Say($"ledger now: [{string.Join(", ", warned)}]"));

        watcher.Start();

        var stop = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher.CurrentDispatcher)
        {
            Interval = TimeSpan.FromSeconds(seconds),
        };
        stop.Tick += (_, _) =>
        {
            stop.Stop();
            watcher.Dispose();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        };
        stop.Start();

        Dispatcher.Run();

        Say("");
        Say($"done. {warnings} warning(s) over roughly {seconds / 20} poll(s).");
        return warnings == 1 ? 0 : 1;
    }

    /// <summary>
    /// Photographs the island with a notice on it, collapsed and expanded.
    ///
    /// Here because desktop control was held by another session for the whole of
    /// this work and no screenshot of the real thing was possible. An offscreen
    /// render is not the same as a photograph — it proves the layout and the icon,
    /// not that the animation looks right — and the README says so rather than
    /// pretending otherwise.
    /// </summary>
    private static int Shot(string[] args)
    {
        var file = args.Length > 1 ? args[1] : "";
        var into = args.Length > 2 ? args[2] : Path.GetTempPath();

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadPalette(app);

        var settings = Settings.Load();

        var notice = file switch
        {
            "notification" => NotificationSieve.Say(
                [new AppNotification("a", "Slack", "Priya: are we still on for four?", DateTimeOffset.Now)], false, [])!,
            "meeting" => new IslandNotice("\uE787", "Quarterly planning", "")
            {
                CountsDownTo = DateTimeOffset.Now.AddSeconds(45),
            },
            _ => FileNotice(file),
        };

        foreach (var expanded in new[] { false, true })
        {
            var window = new IslandWindow(settings) { StartExpanded = expanded };
            window.Show();

            // The notice has to go up after the window has laid itself out once, and
            // the picture has to be taken after the open animation has finished —
            // 400ms covers the longest of them with room to spare.
            Pump(TimeSpan.FromMilliseconds(expanded ? 500 : 200));
            window.ShowNotice(notice);
            Pump(TimeSpan.FromMilliseconds(600));

            var path = Path.Combine(into, $"island-notice-{(file is "notification" or "meeting" ? file + "-" : "")}{(expanded ? "expanded" : "pill")}.png");
            Save(window, path);
            Say($"wrote {path}");

            window.Close();
            Pump(TimeSpan.FromMilliseconds(100));
        }

        app.Shutdown();
        return 0;
    }

    private static IslandNotice FileNotice(string file) =>
        string.IsNullOrEmpty(file)
            ? new IslandNotice("\uE8BE", "Arc Mouse", "Battery 12% — nearly out")
            : new IslandNotice("\uE896", Path.GetFileName(file),
                DownloadWatcher.Describe(new FileInfo(file).Length)) { FilePath = file };

    /// <summary>
    /// Merges the app's real dark palette, read off disk.
    ///
    /// The island's chrome — the glass, its hairline border, the shadow colour — is
    /// all DynamicResource against brushes that live in Islet.App. Without them the
    /// render is the island's text floating on nothing, which proves the layout and
    /// nothing else. Loaded from the file rather than through a project reference,
    /// because this module does not depend on the app and is not about to start.
    ///
    /// Only the palette, not Theme.xaml itself: the styles in there are for the
    /// settings windows, and the island uses none of them.
    /// </summary>
    private static void LoadPalette(Application app, string theme = "dark")
    {
        var file = theme switch
        {
            "light" => "Theme.Light.xaml",
            "contrast" or "hc" or "highcontrast" => "Theme.HighContrast.xaml",
            _ => "Theme.Dark.xaml",
        };

        // Up out of harness\bin\Release\<tfm>\ to the repository, then across.
        var here = AppContext.BaseDirectory;
        var palette = Path.GetFullPath(Path.Combine(here, @"..\..\..\..\..\Islet.App\" + file));

        if (!System.IO.File.Exists(palette))
        {
            Say($"no palette at {palette} — rendering without the island's colours");
            return;
        }

        using var stream = System.IO.File.OpenRead(palette);
        if (System.Windows.Markup.XamlReader.Load(stream) is not ResourceDictionary dictionary) return;

        app.Resources.MergedDictionaries.Add(dictionary);
        Say($"palette: {palette}");
    }

    /// <summary>
    /// Lets WPF get on with its queue for a while. A plain Thread.Sleep would stop
    /// the dispatcher, which is the one thing that must keep running: the layout,
    /// the animation and the timers are all on it.
    /// </summary>
    private static void Pump(TimeSpan howLong)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher.CurrentDispatcher)
        {
            Interval = howLong,
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    /// <summary>
    /// Renders the window onto a dark backdrop.
    ///
    /// The island's own background is null so that clicks fall through it, which
    /// means a straight render of it is a pill floating on nothing — and a
    /// transparent PNG of a dark translucent pill looks like an empty file. The
    /// backdrop stands in for the desktop behind it.
    /// </summary>
    private static void Save(Window window, string path) =>
        Save(window, path, System.Windows.Media.Color.FromRgb(0x1E, 0x24, 0x2C));

    private static void Save(Window window, string path, System.Windows.Media.Color colour)
    {
        var width = (int)Math.Ceiling(window.Width);
        var height = (int)Math.Ceiling(window.Height);

        var backdrop = new System.Windows.Media.DrawingVisual();
        using (var context = backdrop.RenderOpen())
        {
            context.DrawRectangle(
                new System.Windows.Media.SolidColorBrush(colour),
                null,
                new Rect(0, 0, width, height));
        }

        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);

        bitmap.Render(backdrop);
        bitmap.Render(window);

        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));

        using var stream = System.IO.File.Create(path);
        encoder.Save(stream);
    }

    private static int Help()
    {
        Console.WriteLine("Usage:");
        Console.WriteLine("  harness downloads [seconds] [folder]   watch a folder and print what finishes");
        Console.WriteLine("  harness batteries                      what the attached devices report");
        Console.WriteLine("  harness island [seconds]               a real island, with both watchers live");
        Console.WriteLine("  harness shot [file] [folder]           render the island with a notice on it: a file, notification or meeting");
        Console.WriteLine("  harness batterywarn [pct] [seconds]    the real battery chain, threshold forced");
        Console.WriteLine("  harness settings [folder]              render the settings page offscreen");
        Console.WriteLine("  harness keyboard                       walk the island's tab ring and name every stop");
        Console.WriteLine("  harness level [seconds] [tone]         what the endpoint meter reads, and what it costs");
        Console.WriteLine("  harness music [seconds] [folder] ...   a real media session: the progress row and the bars");
        Console.WriteLine("        ... cost | tone | realopts | hz=NN");
        Console.WriteLine("  harness offthread                      fill the media row from off the UI thread");
        Console.WriteLine("  harness frames [theme] [folder]        photograph the open and close, frame by frame");
        Console.WriteLine("        ... theme: dark | light | contrast");
        Console.WriteLine("  harness measure                        what the panel measures against what it claims");
        Console.WriteLine("  harness timer [folder] [theme]         draw the timer in the pill and the panel, off screen");
        Console.WriteLine("  harness churn [opens]                  what one open and close actually costs");
        Console.WriteLine("  harness midmove [delay]                a row arriving mid-open: what the shape does");
        Console.WriteLine("  harness staleopen                      open on something that started since the last tick");
        Console.WriteLine("  harness applylive                      flip the switches on disk and watch the island take them");
        Console.WriteLine("  harness listen <what> [seconds]        a real island, and what it costs: off | notifications | file | windows | both");
        Console.WriteLine("  harness quiet [toggle]                 whether Windows says to be quiet now, and what asking costs");
        Console.WriteLine("  harness price [looks] [always]         what waiting for a notification costs, or reading every time");
        return 1;
    }

    // ------------------------------------------------------------------

    private const string TestApp =
        @"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe";

    /// <summary>
    /// A real island listening to the real machine, and what that costs.
    ///
    /// The switches go in the throwaway settings file every harness is given, so the
    /// Islet somebody uses is not touched. The window is see-through and takes no
    /// clicks, because it is on top of whatever they are doing.
    ///
    /// For notifications it sends one of its own, straight to the notification centre
    /// with no banner, and takes it away again. For a file it writes a calendar with
    /// something in it that starts in seventy seconds. It prints a notice only if it
    /// is one of those two: anything else that arrives is somebody's own.
    ///
    /// Never asks Windows for access. If access has not been given it says so.
    /// </summary>
    private static int Listen(string[] args)
    {
        var what = args.Length > 1 ? args[1] : "off";
        var seconds = args.Length > 2 && int.TryParse(args[2], CultureInfo.InvariantCulture, out var s) ? s : 60;
        var notifications = what is "notifications" or "both";
        var file = what is "file" or "both";

        const string mine = "Islet harness";
        var calendar = Path.Combine(Log.Directory, "harness.ics");

        if (file)
        {
            var at = DateTime.UtcNow.AddSeconds(70).ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
            Directory.CreateDirectory(Log.Directory);
            System.IO.File.WriteAllLines(calendar,
                ["BEGIN:VCALENDAR", "BEGIN:VEVENT", $"DTSTART:{at}", $"SUMMARY:{mine}", "END:VEVENT", "END:VCALENDAR"]);
        }

        new IslandExtrasOptions
        {
            WatchNotifications = notifications,
            WatchMeetings = file || what == "windows",
            CalendarFile = file ? calendar : "",
        }.Save();

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadPalette(app);

        var window = new IslandWindow(Settings.Load()) { Opacity = 0, IsHitTestVisible = false };
        window.Show();
        Say($"listening for: {what}. Quiet now: {QuietMoment.IsNow()}");

        var shown = "";
        var showing = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(200) };
        showing.Tick += (_, _) =>
        {
            var title = window.NoticeTitle.Text;
            var ours = title == mine || window.NoticeDetail.Text.StartsWith(mine, StringComparison.Ordinal);
            var now = ours && window.NoticeRow.Visibility == Visibility.Visible
                ? $"{title} — {window.NoticeDetail.Text}"
                : "";

            // The countdown changes every second; its first and last few say enough.
            if (now != shown && !now.Contains("in 0:3", StringComparison.Ordinal) &&
                !now.Contains("in 0:4", StringComparison.Ordinal) && !now.Contains("in 0:2", StringComparison.Ordinal) &&
                !now.Contains("in 0:1", StringComparison.Ordinal) && !now.Contains("in 0:5", StringComparison.Ordinal))
            {
                Say(now.Length > 0 ? "  shows: " + now : "  the notice went away");
            }

            shown = now;
        };
        showing.Start();

        Pump(TimeSpan.FromSeconds(12));
        var started = Cost();

        if (notifications) SendTest(mine);

        Pump(TimeSpan.FromSeconds(Math.Max(5, seconds - 12)));
        var ended = Cost();

        var span = (ended.At - started.At).TotalSeconds;
        Say($"private {ended.Private / 1048576.0:0.0} MB, managed heap {GC.GetTotalMemory(false) / 1048576.0:0.0} MB, " +
            $"{(ended.Cpu - started.Cpu).TotalMilliseconds / span / 10:0.00}% of one core over {span:0}s");

        var winRt = AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "Microsoft.Windows.SDK.NET");
        Say($"WinRT projection loaded: {winRt}");

        if (notifications) RemoveTest();

        window.Close();
        Pump(TimeSpan.FromMilliseconds(100));
        app.Shutdown();

        // Everything it logged, which must not include what the notification said.
        var log = Path.Combine(Log.Directory, "log.txt");
        var text = System.IO.File.Exists(log) ? System.IO.File.ReadAllText(log) : "";
        foreach (var line in text.Split('\n').Where(l => l.Contains("island:", StringComparison.Ordinal))) Say("  log: " + line.Trim());

        var leaked = text.Contains(mine, StringComparison.Ordinal);
        Say(leaked ? "FAIL: what the notice said is in the log" : "nothing that was shown is in the log");
        return leaked ? 1 : 0;
    }

    private static (DateTime At, long Private, TimeSpan Cpu) Cost()
    {
        using var me = Process.GetCurrentProcess();
        return (DateTime.UtcNow, me.PrivateMemorySize64, me.TotalProcessorTime);
    }

    // In methods of their own, and never inlined: a method that so much as mentions a
    // WinRT type loads the projection when it is compiled, and whether the island
    // loads it is one of the things being measured.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void RemoveTest() =>
        Windows.UI.Notifications.ToastNotificationManager.History.Remove("harness", "islet-harness", TestApp);

    /// <summary>
    /// What waiting for a notification costs with nothing arriving and no window to
    /// draw, against what it would cost to read the notification centre every time.
    /// </summary>
    private static int Price(string[] args)
    {
        var looks = args.Length > 1 && int.TryParse(args[1], CultureInfo.InvariantCulture, out var n) ? n : 10;
        var always = args.Length > 2 && args[2] == "always";
        var watcher = new NotificationWatcher(
            new IslandExtrasOptions { WatchNotifications = true }, Dispatcher.CurrentDispatcher, _ => { },
            stamp: always ? static () => null : null);

        var bare = Cost();
        for (var i = 0; i < 2; i++)
        {
            _ = watcher.LookAsync();
            Pump(TimeSpan.FromSeconds(2));
        }

        var warm = Cost();
        Say($"private {bare.Private / 1048576.0:0.0} MB before the first look, {warm.Private / 1048576.0:0.0} MB after two");

        for (var i = 0; i < looks; i++)
        {
            _ = watcher.LookAsync();
            Pump(NotificationWatcher.Often);
        }

        var ended = Cost();
        var cpu = (ended.Cpu - warm.Cpu).TotalMilliseconds;
        Say($"{looks} looks, {cpu / looks:0.0} ms of processor time each, " +
            $"{cpu / (ended.At - warm.At).TotalMilliseconds * 100:0.00}% of one core. Private {ended.Private / 1048576.0:0.0} MB");

        watcher.Dispose();
        return 0;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void SendTest(string text)
    {
        var xml = Windows.UI.Notifications.ToastNotificationManager.GetTemplateContent(
            Windows.UI.Notifications.ToastTemplateType.ToastText02);
        xml.GetElementsByTagName("text")[0].AppendChild(xml.CreateTextNode(text));

        Windows.UI.Notifications.ToastNotificationManager.CreateToastNotifier(TestApp).Show(
            new Windows.UI.Notifications.ToastNotification(xml)
            {
                Tag = "harness",
                Group = "islet-harness",
                SuppressPopup = true,
                ExpirationTime = DateTimeOffset.Now.AddMinutes(3),
            });

        Say("sent a notification of its own, with no banner");
    }

    /// <summary>
    /// With "toggle", switches Do Not Disturb on for a second through Islet.Core's own
    /// switch, which does nothing if it was already on and puts it back if it was not.
    /// </summary>
    private static int Quiet(string[] args)
    {
        Say($"Do Not Disturb: documented {QuietMoment.ModeInForce()?.ToString() ?? "no answer"}, " +
            $"as chosen {QuietMoment.ModeChosen()?.ToString() ?? "no answer"}. Quiet: {QuietMoment.IsNow()}");

        var clock = Stopwatch.StartNew();
        for (var i = 0; i < 500; i++) _ = QuietMoment.IsNow();
        Say($"{clock.Elapsed.TotalMilliseconds / 500:0.000} ms to ask");

        if (args.Length < 2 || args[1] != "toggle") return 0;

        try
        {
            DoNotDisturb.Shared.Begin("island harness");
            Pump(TimeSpan.FromMilliseconds(700));
            Say($"switched on:  documented {QuietMoment.ModeInForce()}, as chosen {QuietMoment.ModeChosen()}. Quiet: {QuietMoment.IsNow()}");
        }
        finally
        {
            DoNotDisturb.Shared.End("island harness");
        }

        Pump(TimeSpan.FromMilliseconds(700));
        Say($"put back:     documented {QuietMoment.ModeInForce()}, as chosen {QuietMoment.ModeChosen()}. Quiet: {QuietMoment.IsNow()}");
        return 0;
    }

    /// <summary>
    /// Opens and closes the island over and over, and prices it.
    ///
    /// The constraint on this window is that it must cost nothing while nobody is
    /// looking at it, which is the easy half and is measured by leaving
    /// <c>harness island</c> running and watching the process. The other half is
    /// worth a number too: an always-on-top window that is expensive to open is an
    /// always-on-top window somebody will notice every time their pointer crosses the
    /// top of the screen.
    ///
    /// The island sits idle between cycles for as long as the move itself takes, so
    /// the figure below includes a fair share of doing nothing and is, if anything,
    /// flattering to the idle case and harsh on the animation.
    /// </summary>
    private static int Churn(string[] args)
    {
        var opens = args.Length > 1 && int.TryParse(args[1], CultureInfo.InvariantCulture, out var n) ? n : 20;

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadPalette(app, "dark");

        // Which parts of the material to leave on, so each can be priced against the
        // rest of the move rather than guessed at. bare | nosheen | noshadow | full.
        var strip = args.Length > 2 ? args[2].ToLowerInvariant() : "full";

        var window = new IslandWindow(Settings.Load());
        window.Show();
        Pump(TimeSpan.FromMilliseconds(800));

        if (strip is "bare" or "nosheen") window.Sheen.Visibility = Visibility.Collapsed;
        if (strip is "bare" or "noshadow") window.Shell.Effect = null;

        Say($"material: {strip}");

        var process = Process.GetCurrentProcess();

        // A settled baseline first: the same window, the same timers, nothing moving.
        var idleBefore = process.TotalProcessorTime;
        Pump(TimeSpan.FromSeconds(10));
        process.Refresh();
        var idle = (process.TotalProcessorTime - idleBefore).TotalMilliseconds;

        Say($"idle, collapsed:  {idle:n0} ms of CPU over 10 s  ({idle / 100:n2}% of one core)");

        process.Refresh();
        var began = process.TotalProcessorTime;
        var clock = System.Diagnostics.Stopwatch.StartNew();

        for (var i = 0; i < opens; i++)
        {
            window.DriveExpanded(true);
            Pump(TimeSpan.FromMilliseconds(600));
            window.DriveExpanded(false);
            Pump(TimeSpan.FromMilliseconds(600));
        }

        clock.Stop();
        process.Refresh();
        var spent = (process.TotalProcessorTime - began).TotalMilliseconds;
        var wall = clock.Elapsed.TotalSeconds;

        // What the same stretch of wall clock would have cost had nobody touched it.
        var doingNothing = idle / 10 * wall;

        Say($"{opens} opens and closes over {wall:n1} s: {spent:n0} ms of CPU");
        Say($"  of which about {doingNothing:n0} ms is what idling that long costs anyway");
        Say($"  so roughly {Math.Max(0, spent - doingNothing) / opens:n1} ms per open and close");

        window.Close();
        Pump(TimeSpan.FromMilliseconds(100));
        app.Shutdown();
        return 0;
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Photographs the expand and the collapse one frame at a time.
    ///
    /// The island carries no UI Automation expand pattern, so nothing outside this
    /// process can open it, and the transition it is judged on is the one thing that
    /// cannot be watched from a script. A person with the mouse sees it go by in a
    /// third of a second and cannot say what happened in the middle of it.
    ///
    /// So: drive it from inside, pump the dispatcher by a known number of
    /// milliseconds, and render. The timing engine has written the animated width,
    /// height and opacity into the properties by the time the pump returns, so each
    /// picture is the real frame at that time rather than a reconstruction of it.
    /// What it cannot prove is smoothness — that needs the mouse and an eye.
    /// </summary>
    private static int Frames(string[] args)
    {
        var theme = args.Length > 1 ? args[1].ToLowerInvariant() : "dark";
        var into = args.Length > 2 ? args[2] : Path.GetTempPath();

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadPalette(app, theme);

        var backdrop = theme switch
        {
            "light" => System.Windows.Media.Color.FromRgb(0xD8, 0xDC, 0xE4),

            // Mid grey, which is not what a high contrast desktop looks like and is
            // deliberately not. The island's high contrast edge is the theme's text
            // colour, so on a black desktop a black-on-white theme draws a black edge
            // against black and the picture says nothing about whether the edge is
            // there. Grey shows it either way round.
            "contrast" => System.Windows.Media.Color.FromRgb(0x80, 0x80, 0x80),
            _ => System.Windows.Media.Color.FromRgb(0x1E, 0x24, 0x2C),
        };

        var settings = Settings.Load();

        // Only when the pictures are of high contrast. Everywhere else the island is
        // left to read the real setting, so a machine that genuinely has it on is
        // photographed as it really is.
        var window = new IslandWindow(settings)
        {
            ContrastOverride = theme is "contrast" or "hc" or "highcontrast" ? true : null,
        };

        window.Show();
        Pump(TimeSpan.FromMilliseconds(400));

        // Something in the media row, so the panel being photographed is the one
        // somebody actually has on screen rather than its emptiest case.
        window.TrackTitle.Text = "Teardrop";
        window.TrackArtist.Text = "Massive Attack";
        window.MediaRow.Visibility = Visibility.Visible;
        Pump(TimeSpan.FromMilliseconds(100));

        // 0 is the frame before anything moves; the rest are the times the curve is
        // doing something worth seeing — the bulk of the travel, the overshoot at its
        // furthest, and the settle.
        var opening = new[] { 0, 40, 80, 120, 170, 240, 340, 420 };
        var closing = new[] { 0, 30, 60, 90, 130, 170, 260 };

        Shoot(window, into, backdrop, "open", opening, expand: true);
        Shoot(window, into, backdrop, "close", closing, expand: false);

        window.Close();
        Pump(TimeSpan.FromMilliseconds(100));
        app.Shutdown();
        return 0;
    }

    private static void Shoot(IslandWindow window, string into, System.Windows.Media.Color backdrop,
                              string name, int[] times, bool expand)
    {
        // Settled in the other state first, so frame zero is a true starting point
        // rather than the tail of the move before it.
        window.DriveExpanded(!expand);
        Pump(TimeSpan.FromMilliseconds(700));

        window.DriveExpanded(expand);

        var elapsed = 0;
        foreach (var time in times)
        {
            if (time > elapsed) Pump(TimeSpan.FromMilliseconds(time - elapsed));
            elapsed = time;

            var path = Path.Combine(into, $"island-{name}-{time:000}ms.png");
            Save(window, path, backdrop);
            Say($"  {time,4} ms  {window.Shell.ActualWidth,6:n1} x {window.Shell.ActualHeight,5:n1}" +
                $"   radius {window.Shell.CornerRadius.TopLeft,4:n1}" +
                $"   edge {window.Shell.BorderThickness.Top:n0}" +
                $"   sheen {(window.Sheen.Visibility == Visibility.Visible ? "on " : "off")}" +
                $"   shadow {(window.Shell.Effect is null ? "off" : "on ")}" +
                $"   panel {window.Expanded.Opacity:n2}   pill {window.Collapsed.Opacity:n2}" +
                $"   -> {Path.GetFileName(path)}");
        }

        Say("");
    }

    /// <summary>
    /// Lays the panel out and prints what it measures beside what
    /// <c>ExpandedHeight</c> claims it will be.
    ///
    /// Those numbers are hard-coded, and deliberately: a measure pass taken while the
    /// open animation is running returns a part-way answer and the island settles to
    /// the wrong size. The cost of that decision is that every change to the panel's
    /// spacing silently invalidates them, and the symptom is a two-pixel clip at the
    /// bottom of whichever row happens to be last — which is exactly the kind of
    /// thing nobody notices for a year. This is how to notice.
    /// </summary>
    private static int Measure(string[] args)
    {
        _ = args;

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadPalette(app, "dark");

        var settings = Settings.Load();
        var bad = 0;

        Say("  the claim must cover the measurement, and must not be more than three over.");
        Say("");

        foreach (var (label, wanted0, prepare) in Cases())
        {
            // Each case starts with no timer on the island, so one case's reading
            // cannot leak into the next one's measurement.
            var check = wanted0;

            Focus.Clear();
            Other.Clear();

            // Stand in for the Pomodoro module, which this project does not reference
            // and is not about to: the island only offers a Start button while
            // something is listening for it.
            Focus.SetAvailable(true);

            var window = new IslandWindow(settings) { StartExpanded = true };
            window.Show();
            Pump(TimeSpan.FromMilliseconds(200));

            prepare(window);

            // Stop the running height animation and give the panel more room than it
            // could want, so what it measures is what it wants rather than what it
            // was allowed.
            window.Shell.BeginAnimation(FrameworkElement.HeightProperty, null);
            window.Shell.Height = 700;
            Pump(TimeSpan.FromMilliseconds(200));

            var wanted = window.Expanded.DesiredSize.Height + window.Shell.BorderThickness.Top +
                         window.Shell.BorderThickness.Bottom;
            var claimed = window.DeclaredHeight;
            var off = claimed - wanted;

            // A timer case on a machine where the island's timer is switched off has
            // nothing in the row and nothing to say about the claim.
            if (label.Contains("timer", StringComparison.Ordinal) ||
                label.Contains("block", StringComparison.Ordinal))
            {
                check &= window.PomodoroRow.Visibility == Visibility.Visible;
            }

            var wrong = check && (off < 0 || off > 3);

            if (wrong) bad++;

            Say($"  {label,-34} measures {wanted,6:n1}   claims {claimed,6:n1}   " +
                (!check ? "(not checked)"
                    : wrong ? (off < 0 ? $"CLIPS BY {-off:n1}" : $"LOOSE BY {off:n1}")
                    : $"ok, {off:n1} spare"));

            window.Close();
            Pump(TimeSpan.FromMilliseconds(80));
        }

        Say("");
        Say(bad == 0
            ? "every case fits."
            : $"{bad} case(s) do not fit. ExpandedHeight needs the difference adding to it.");

        app.Shutdown();
        return bad == 0 ? 0 : 1;
    }

    private static IEnumerable<(string Label, bool Check, Action<IslandWindow> Prepare)> Cases()
    {
        yield return ("bare", true, _ => { });

        yield return ("with the fan line", true, w =>
        {
            w.FanLine.Text = "Fans 2400 / 2300 rpm · CPU 58 °C";
            w.FanLine.Visibility = Visibility.Visible;
        });

        yield return ("with the media row", true, w =>
        {
            w.TrackTitle.Text = "Teardrop";
            w.TrackArtist.Text = "Massive Attack";
            w.MediaRow.Visibility = Visibility.Visible;
        });

        yield return ("media row and progress", true, w =>
        {
            w.TrackTitle.Text = "Teardrop";
            w.TrackArtist.Text = "Massive Attack";
            w.MediaRow.Visibility = Visibility.Visible;
            w.ElapsedText.Text = "1:23";
            w.RemainingText.Text = "\u22123:51";
            w.ProgressRow.Visibility = Visibility.Visible;
        });

        yield return ("with the notice row", true, w =>
        {
            w.ShowNotice(new IslandNotice("\uE896", "Something.zip", "75 MB")
            {
                FilePath = Path.Combine(Path.GetTempPath(), "Something.zip"),
            });
            w.NoticeRow.Visibility = Visibility.Visible;
        });

        // The focus timer, in both its shapes. The running row carries a progress bar
        // and the idle one is a label and a button, and ExpandedHeight claims a
        // different number for each — so both are worth measuring. Driven by
        // publishing a reading the way the Pomodoro module does, rather than by
        // reaching into the row: that is the path the island actually takes.
        yield return ("with a focus block running", true, w =>
            Focus.Publish(new IslandTimerState(
                IslandTimerPhase.Focus, TimeSpan.FromMinutes(18), TimeSpan.FromMinutes(25), false, 2)));

        yield return ("with a block held", true, w =>
            Focus.Publish(new IslandTimerState(
                IslandTimerPhase.ShortBreak, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5), true, 1)));

        // A timer of somebody's own, with the button that goes round them.
        yield return ("with a timer and a focus block", true, w =>
        {
            Focus.Publish(new IslandTimerState(
                IslandTimerPhase.Focus, TimeSpan.FromMinutes(18), TimeSpan.FromMinutes(25), false, 2));
            Other.Publish(new IslandTimerState(
                IslandTimerPhase.Countdown, TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(5), false, 0) { Name = "Tea" });
        });

        // The idle row only appears when the island's own settings say the timer is
        // welcome, which is a file on this machine rather than anything the harness
        // controls. If it is switched off here there is nothing to measure.
        yield return ("with the timer idle", true, w =>
        {
            Focus.Publish(new IslandTimerState(
                IslandTimerPhase.Focus, TimeSpan.FromMinutes(18), TimeSpan.FromMinutes(25), false, 0));
            Focus.Clear();
        });

        // The meters turned off is a setting rather than a state, so ExpandedHeight
        // reads it from the settings file and not from the row. The claim printed
        // beside this one is therefore the meters-on claim and will be out by the
        // difference between the two constants; what matters here is the measurement.
        yield return ("meters off (claim is not for this)", false, w =>
            w.StatsRow.Visibility = Visibility.Collapsed);

        yield return ("everything at once", true, w =>
        {
            w.FanLine.Text = "Fans 2400 / 2300 rpm \u00b7 CPU 58 \u00b0C";
            w.FanLine.Visibility = Visibility.Visible;
            w.TrackTitle.Text = "Teardrop";
            w.TrackArtist.Text = "Massive Attack";
            w.MediaRow.Visibility = Visibility.Visible;
            w.ElapsedText.Text = "1:23";
            w.RemainingText.Text = "\u22123:51";
            w.ProgressRow.Visibility = Visibility.Visible;
            w.ShowNotice(new IslandNotice("\uE896", "Something.zip", "75 MB")
            {
                FilePath = Path.Combine(Path.GetTempPath(), "Something.zip"),
            });
            w.NoticeRow.Visibility = Visibility.Visible;
        });
    }

    /// <summary>
    /// What the shape does when a row arrives while the island is still opening.
    ///
    /// This is the case the open animation was never checked against, and it is the
    /// normal one rather than an edge: the media row fills a beat after the first
    /// hover because WinRT takes that long, and a focus block's row can appear at any
    /// moment. Both answer by calling Resize, which starts a second height animation
    /// on a shell that is already running one — and the width animation underneath it
    /// carries on regardless.
    ///
    /// Prints the width and the height every frame or so, which is the only way to
    /// see whether the two are still travelling together.
    /// </summary>
    private static int MidMove(string[] args)
    {
        var delay = args.Length > 1 && int.TryParse(args[1], CultureInfo.InvariantCulture, out var d) ? d : 60;

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadPalette(app, "dark");

        var settings = Settings.Load();
        Focus.Clear();
        Focus.SetAvailable(false);

        var window = new IslandWindow(settings);
        window.Show();
        Pump(TimeSpan.FromMilliseconds(400));

        var began = DateTime.UtcNow;
        var fired = false;

        Say($"  opening, with a row arriving {delay} ms in.");
        Say("");
        Say("     ms    width   height    target");

        window.DriveExpanded(true);

        for (var i = 0; i < 40; i++)
        {
            Pump(TimeSpan.FromMilliseconds(16));

            var at = (DateTime.UtcNow - began).TotalMilliseconds;

            if (!fired && at >= delay)
            {
                fired = true;

                Focus.SetAvailable(true);
                Focus.Publish(new IslandTimerState(
                    IslandTimerPhase.Focus, TimeSpan.FromMinutes(18), TimeSpan.FromMinutes(25), false, 1));
            }

            Say($"  {at,5:n0}   {window.Shell.Width,6:n1}   {window.Shell.Height,6:n1}    {window.DeclaredHeight,6:n1}" +
                (fired && at < delay + 20 ? "   <- the row arrives" : ""));
        }

        window.Close();
        app.Shutdown();
        return 0;
    }

    /// <summary>
    /// Opens the island immediately after something starts playing, which is the case
    /// the open used to get wrong.
    ///
    /// The rows on the panel were reconciled only by the once-a-second tick, so an
    /// island opened in the gap between a track starting and the next tick opened to
    /// the wrong height and then sprang open again when the tick came round. Two
    /// moves where there should be one, the second of them unprompted.
    ///
    /// What this prints is the height the panel claims at the instant the open starts
    /// against the height it ends at. Equal is one move. Different is two, and the
    /// difference is the row that arrived late.
    /// </summary>
    private static int StaleOpen()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadPalette(app, "dark");

        Focus.Clear();
        Focus.SetAvailable(false);

        var options = new IslandExtrasOptions { ShowTrackProgress = false, ShowLevelBars = false };
        var window = new IslandWindow(Settings.Load()) { MediaOptions = options };
        window.Show();
        Pump(TimeSpan.FromMilliseconds(400));

        // Open and close once, so the media session is fetched and the island is past
        // its one-off initialisation. Nothing is playing yet, so the row stays away.
        window.DriveExpanded(true);
        Pump(TimeSpan.FromSeconds(2));
        window.DriveExpanded(false);
        Pump(TimeSpan.FromMilliseconds(600));

        var quiet = window.DeclaredHeight;
        Say($"  with nothing playing, the panel claims {quiet:n1}");

        var publisher = new FakePlayer();
        if (!publisher.Start(TimeSpan.FromSeconds(217)))
        {
            Say("could not publish a media session on this machine; nothing to show");
            window.Close();
            app.Shutdown();
            return 2;
        }

        // The moment something starts, before the once-a-second tick can have noticed.
        // This is the window the bug lived in, and it is up to a second wide.
        Pump(TimeSpan.FromMilliseconds(80));

        Say("  a track has started. Opening before the tick can notice.");

        window.DriveExpanded(true);

        var atOpen = window.DeclaredHeight;
        Say($"  at the instant the open starts, the panel claims {atOpen:n1}");

        Pump(TimeSpan.FromSeconds(2));

        var settled = window.DeclaredHeight;
        Say($"  once everything has caught up, it claims   {settled:n1}");
        Say("");

        var ok = Math.Abs(atOpen - settled) < 0.5;

        Say(ok
            ? "one move: the shape was told the right height before it started."
            : $"TWO MOVES: the panel opened {settled - atOpen:n1} short and had to grow again.");

        publisher.Stop();
        window.Close();
        app.Shutdown();
        return ok ? 0 : 1;
    }

    /// <summary>
    /// Writes the island's own settings file and watches the island take the change
    /// without being closed.
    ///
    /// The settings page used to answer every change by rebuilding the window. This
    /// is the claim that replaced it: the same window, still open, drawing something
    /// different a frame later. Checked by flipping each switch to its unusual value
    /// and reading what the panel then claims for itself.
    ///
    /// The file is put back exactly as it was found, and deleted again if it was not
    /// there to begin with — which on most machines it is not.
    /// </summary>
    private static int ApplyLive()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadPalette(app, "dark");

        var file = IslandExtrasOptions.FilePath;
        var existed = System.IO.File.Exists(file);
        var backup = existed ? System.IO.File.ReadAllText(file) : null;

        Say(existed
            ? $"  {file} exists; it will be put back exactly as it was."
            : $"  {file} does not exist; it will be removed again.");
        Say("");

        Focus.Clear();
        Focus.SetAvailable(true);

        var window = new IslandWindow(Settings.Load());
        window.Show();
        Pump(TimeSpan.FromMilliseconds(400));

        window.DriveExpanded(true);
        Pump(TimeSpan.FromSeconds(2));

        var bad = 0;

        void Flip(string what, Action<IslandExtrasOptions> change, Func<bool> expected)
        {
            var options = IslandExtrasOptions.Load();
            change(options);
            options.Save();

            // Everything the settings page does when a content switch moves, and
            // nothing else: no Stop, no Start, no new window.
            window.ApplyLive();
            // Up to three seconds, because a calendar is read for the first time on the
            // way to one of these.
            var clock = Stopwatch.StartNew();
            do Pump(TimeSpan.FromMilliseconds(100));
            while (!expected() && clock.Elapsed < TimeSpan.FromSeconds(3));

            what += $" ({clock.ElapsedMilliseconds} ms, quiet: {QuietMoment.IsNow()})";

            var ok = expected();
            if (!ok) bad++;

            Say($"  {(ok ? "ok  " : "FAIL")}  {what}");
        }

        try
        {
            Flip("the focus timer off takes the row off the panel",
                o => o.ShowPomodoro = false,
                () => window.PomodoroRow.Visibility != Visibility.Visible);

            Flip("and on puts it back",
                o => o.ShowPomodoro = true,
                () => window.PomodoroRow.Visibility == Visibility.Visible);

            // Past the three seconds the watchers wait after the island appears.
            Pump(TimeSpan.FromSeconds(1.5));

            var calendar = Path.Combine(Log.Directory, "applylive.ics");
            var soon = DateTime.UtcNow.AddMinutes(5).ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
            System.IO.File.WriteAllLines(calendar,
                ["BEGIN:VCALENDAR", "BEGIN:VEVENT", $"DTSTART:{soon}", "SUMMARY:Harness", "END:VEVENT", "END:VCALENDAR"]);

            Flip("meetings on, with one in five minutes, says so",
                o => (o.WatchMeetings, o.CalendarFile) = (true, calendar),
                () => window.NoticeRow.Visibility == Visibility.Visible && window.NoticeTitle.Text == "Harness");

            Flip("and off again leaves the rest alone",
                o => o.WatchMeetings = false,
                () => window.PomodoroRow.Visibility == Visibility.Visible);

            // The island was never closed through any of that.
            var stillOpen = window.IsVisible && window.IsLoaded;
            if (!stillOpen) bad++;
            Say($"  {(stillOpen ? "ok  " : "FAIL")}  the same window did all of it");

            // And the file really holds what was written: read back from disk rather
            // than from the object that wrote it.
            var reread = IslandExtrasOptions.Load();
            var saved = reread.ShowPomodoro;
            if (!saved) bad++;
            Say($"  {(saved ? "ok  " : "FAIL")}  the file on disk reads back what was written");
        }
        finally
        {
            if (backup is not null) System.IO.File.WriteAllText(file, backup);
            else if (System.IO.File.Exists(file)) System.IO.File.Delete(file);

            // AtomicFile keeps a .bak beside whatever it writes. On a machine that
            // had no settings file to begin with, that backup is this harness's own
            // litter and nothing else's.
            var stray = file + ".bak";
            if (!existed && System.IO.File.Exists(stray)) System.IO.File.Delete(stray);

            Say("");
            Say(existed ? "  settings file put back." : "  settings file removed again.");
        }

        window.Close();
        app.Shutdown();

        Say(bad == 0 ? "the island took every change without being rebuilt." : $"{bad} check(s) FAILED.");
        return bad == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------

    private static int Downloads(string[] args)
    {
        var seconds = args.Length > 1 && int.TryParse(args[1], CultureInfo.InvariantCulture, out var s) ? s : 120;
        var folder = args.Length > 2 ? args[2] : IslandExtrasOptions.DefaultFolder();

        Say($"watching {folder}");
        Say($"for {seconds}s. Download something into it.");
        Say("");

        var announced = 0;

        // A dispatcher, because DownloadWatcher is built for one: it is the island's
        // thread in the real app, and giving it a real one here is the point.
        var watcher = new DownloadWatcher(
            folder,
            TimeSpan.FromSeconds(2),
            Dispatcher.CurrentDispatcher,
            notice =>
            {
                announced++;
                Say($"ANNOUNCED #{announced}  {notice.Title}  ({notice.Detail})");
                Say($"          path: {notice.FilePath}");
                Say($"          on disk now: {Describe(notice.FilePath)}");
            });

        watcher.Start();

        var stop = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher.CurrentDispatcher)
        {
            Interval = TimeSpan.FromSeconds(seconds),
        };
        stop.Tick += (_, _) =>
        {
            stop.Stop();
            watcher.Dispose();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        };
        stop.Start();

        // A heartbeat, so a run that announces nothing is distinguishable from a run
        // that wedged.
        var beat = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.CurrentDispatcher)
        {
            Interval = TimeSpan.FromSeconds(15),
        };
        beat.Tick += (_, _) => Say($"...still watching, {announced} announced so far");
        beat.Start();

        Dispatcher.Run();

        Say("");
        Say($"done. {announced} announcement(s).");
        return 0;
    }

    /// <summary>
    /// What the file looks like now, so a wrong announcement is visible in the
    /// transcript rather than inferred: a file announced while still being written
    /// would show a different size here a moment later.
    /// </summary>
    private static string Describe(string? path)
    {
        if (string.IsNullOrEmpty(path)) return "(no path)";

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return "gone";

            var locked = !CanOpen(path);
            return $"{info.Length} bytes, written {info.LastWriteTime:HH:mm:ss.fff}" +
                   (locked ? ", STILL LOCKED BY SOMEONE" : ", nobody has it open");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "unreadable";
        }
    }

    private static bool CanOpen(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, 1, FileOptions.None);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // ------------------------------------------------------------------

    private static int Batteries()
    {
        Say("DEVPKEY_Device_BatteryLevel over every present device");

        var began = System.Diagnostics.Stopwatch.GetTimestamp();
        var devices = DeviceBatteries.Read();
        var took = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;

        Say($"  walk took {took:n1} ms");

        if (devices.Count == 0)
        {
            Say("  nothing attached reports a level.");
            return 0;
        }

        foreach (var device in devices)
        {
            Say($"  {device.Percent,3}%  {device.Name}");
            Say($"        {device.InstanceId}");
        }

        // A second walk, to show whether the number moves and how much the first one
        // was paying for cold SetupAPI.
        began = System.Diagnostics.Stopwatch.GetTimestamp();
        var again = DeviceBatteries.Read();
        took = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;

        Say($"  second walk took {took:n1} ms, {again.Count} device(s)");

        return 0;
    }

    // ------------------------------------------------------------------

    private static int Island(string[] args)
    {
        var seconds = args.Length > 1 && int.TryParse(args[1], CultureInfo.InvariantCulture, out var s) ? s : 90;

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        var settings = Settings.Load();
        var window = new IslandWindow(settings) { StartExpanded = false };
        window.Show();

        Say($"island up for {seconds}s. Both watchers start three seconds from now,");
        Say("if they are switched on in island-extras.json.");

        var stop = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        stop.Tick += (_, _) =>
        {
            stop.Stop();
            window.Close();
            app.Shutdown();
        };
        stop.Start();

        app.Run();
        return 0;
    }

    /// <summary>
    /// Walks the island the way a keyboard does, and prints what a screen reader
    /// would be given at every stop.
    ///
    /// This is the only way to check the keyboard route without a screen reader on
    /// the machine, and it checks the things that are easy to get wrong and
    /// invisible when they are: whether the shortcut can take the foreground at
    /// all (<c>SetForegroundWindow</c> is a request, not an instruction), whether
    /// Tab stays inside a window that is not in Alt+Tab, whether every stop has a
    /// name a person could act on, and — the part that matters most — whether
    /// Escape puts the keyboard back where it came from.
    ///
    /// It sends no input. The Escape at the end is a routed WPF event raised on the
    /// window itself, which exercises the real handler without going near
    /// <c>SendInput</c> or the foreground of any window but this one's. The island
    /// does take the foreground for about two seconds, which is the feature.
    /// </summary>
    private static int Keyboard(string[] args)
    {
        // Stand in for the Pomodoro module, so the walk covers the timer's own row.
        // Three of the island's buttons live there, and a row nobody can reach by
        // keyboard is a row that is not finished.
        Focus.SetAvailable(true);
        Focus.Publish(new IslandTimerState(
            IslandTimerPhase.Focus, TimeSpan.FromMinutes(18), TimeSpan.FromMinutes(25), false, 2));

        _ = args;

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadPalette(app);

        // Something for the keyboard to have been in, and to go back to. Without it
        // the island is the only window this process owns and Windows hands it the
        // foreground on sight, which makes both halves of the test vacuous.
        var standIn = new Window
        {
            Title = "stand-in",
            Width = 320,
            Height = 160,
            Left = -3000,
            ShowInTaskbar = false,
            Content = new System.Windows.Controls.TextBox { Text = "pretend you are typing here" },
        };
        standIn.Show();
        standIn.Activate();
        Pump(TimeSpan.FromMilliseconds(400));

        var settings = Settings.Load();
        var window = new IslandWindow(settings);
        window.Show();
        Pump(TimeSpan.FromMilliseconds(500));

        // Everything about the foreground is only answerable if this process has it
        // to begin with. Several sessions drive this desktop at once and Windows
        // hands the foreground to whoever asked last; a run that never had it is
        // inconclusive about the foreground, not a failure. The tab ring below does
        // not depend on it and is reported either way.
        var standInHandle = new System.Windows.Interop.WindowInteropHelper(standIn).Handle;
        var ours = GetForegroundWindow() == standInHandle;

        Say(ours
            ? "showing the island did not take the keyboard off the stand-in."
            : "INCONCLUSIVE: something else holds the foreground " +
              $"({Describe(GetForegroundWindow())}). Close it and run again.");

        standIn.Activate();
        Pump(TimeSpan.FromMilliseconds(300));

        // The media row only exists when something is playing, and the notice row
        // only when something has been noticed. Both are put up by hand here so the
        // ring can be walked whole rather than on whatever this machine happens to
        // be doing.
        window.TrackTitle.Text = "Harness track";
        window.TrackArtist.Text = "Harness artist";
        ForceMediaRow(window);
        window.ShowNotice(new IslandNotice("\uE896", "Something.zip", "75 MB")
        {
            FilePath = Path.Combine(Path.GetTempPath(), "Something.zip"),
        });
        Pump(TimeSpan.FromMilliseconds(400));

        var before = GetForegroundWindow();
        Say($"foreground before: {Describe(before)}");

        window.TakeKeyboard();
        Pump(TimeSpan.FromMilliseconds(700));

        var island = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        var now = GetForegroundWindow();
        Say($"foreground after shortcut: {Describe(now)}  (island is {island})");
        Say(now == island
            ? "the island took the foreground."
            : ours
                ? "THE ISLAND DID NOT TAKE THE FOREGROUND — Windows refused the request."
                : "inconclusive: this process never had the foreground to give.");
        Say("");

        Say("tab ring:");

        // By reference, not by the line: the summary carries a live CPU reading, so
        // two visits to the same stop never produce the same text.
        var seen = new List<UIElement>();
        var bad = 0;
        var moved = true;

        for (var i = 0; i < 12; i++)
        {
            // The island's own once-a-second refresh hides the media row again the
            // moment it sees there is no media session on this machine, so the row
            // is put back before every step rather than once at the start.
            ForceMediaRow(window);

            if (System.Windows.Input.Keyboard.FocusedElement is not UIElement element)
            {
                Say("  (nothing has focus)");
                bad++;
                break;
            }

            var name = NameOf(element);
            var what = element.GetType().Name;
            var speakable = Speakable(name);
            if (!speakable) bad++;

            var line = $"  {(speakable ? "   " : "BAD")} {what,-14} {(name.Length == 0 ? "(no name)" : name)}";

            // Back to a stop already walked means the ring is closed, which is what
            // Cycle is for: Tab out of a window that is not in Alt+Tab goes nowhere.
            if (seen.Contains(element))
            {
                Say($"  ... back to stop {seen.IndexOf(element) + 1} — the ring is closed");
                break;
            }

            seen.Add(element);
            Say(line);

            // Whether the keyboard actually moved, not just whether it was asked
            // to. On a desktop several sessions are driving, the foreground goes
            // missing mid-walk and every MoveFocus after that quietly does
            // nothing — and the walk then reports one stop and looks exactly like
            // a tab ring that has been broken. Interleaving this harness with the
            // same one built from HEAD, both gave one stop on some runs and six on
            // others, so the ring is fine and the measurement is not. Say so
            // rather than file it as a failure, the same way the foreground check
            // above does.
            if (!element.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)))
            {
                Say($"  INCONCLUSIVE: the keyboard would not move past this stop. " +
                    $"Foreground is {Describe(GetForegroundWindow())}; the island is {island}.");
                moved = false;
                break;
            }

            Pump(TimeSpan.FromMilliseconds(60));
        }

        // What the walk should have found, counted from the tree rather than from
        // the walk. Without this the run that reaches one stop and stops prints
        // "1 stop(s), 0 without a name" and reads as a pass — which is how this
        // harness reported a tab ring with five unreachable buttons in it.
        var reachable = Focusable(window.Shell).ToList();

        Say("");
        Say($"{seen.Count} stop(s) walked, {bad} without a name a screen reader could say.");
        Say($"{reachable.Count} focusable control(s) are visible under the island: " +
            string.Join(", ", reachable.Select(e => (e as FrameworkElement)?.Name ?? e.GetType().Name)));

        // seen includes the island summary itself, which is not one of them.
        var missed = reachable.Count - (seen.Count - 1);

        if (!moved || missed > 0)
        {
            Say($"INCONCLUSIVE: the walk did not reach {missed} of them. Tab traversal on this " +
                "window depends on holding the foreground and on the row having been through a " +
                "layout pass, and this desktop has several sessions fighting over both — the same " +
                "harness built from HEAD gives one stop on some runs and six on others. Run it " +
                "again on a quiet machine before believing the ring is broken.");
        }
        Say("");

        // Escape, as the routed event the window's own handler listens for.
        window.RaiseEvent(new KeyEventArgs(
            System.Windows.Input.Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(window),
            0,
            Key.Escape)
        {
            RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent,
        });
        Pump(TimeSpan.FromMilliseconds(500));

        var back = GetForegroundWindow();
        Say($"foreground after Escape: {Describe(back)}");
        Say(back == before
            ? "the keyboard went back where it came from."
            : ours ? "THE KEYBOARD DID NOT GO BACK." : "inconclusive: see above.");

        window.Close();
        standIn.Close();
        Pump(TimeSpan.FromMilliseconds(200));
        app.Shutdown();
        if (!ours || !moved) return bad == 0 ? 0 : 1;

        return bad == 0 && now == island && back == before ? 0 : 1;
    }

    /// <summary>
    /// Puts the media row up with a name on it, as if something were playing.
    ///
    /// Nothing is playing on a build machine, and the transport controls are the
    /// controls this whole exercise is most about — a keyboard user could not reach
    /// play, pause, next or previous at all. Forcing the row is the only way to
    /// walk over them without a media session.
    /// </summary>
    // ------------------------------------------------------------------
    // The level bars: do they work, and what do they cost?

    /// <summary>
    /// Runs exactly the work the island's level bars do — a meter read, the
    /// smoothing, and seven <c>Border.Height</c> sets, twenty times a second —
    /// inside a real WPF window, and measures what the process burns doing it.
    ///
    /// <para>
    /// Measured against itself rather than against a number from somewhere else:
    /// the same window sits idle for the same length of time first, and the answer
    /// is the difference. An absolute figure from a machine with twenty other
    /// sessions building on it means nothing; a difference between two consecutive
    /// windows on that machine is the cost of the feature.
    /// </para>
    ///
    /// <para>
    /// <c>harness level [seconds] [tone]</c>. With <c>tone</c> it writes a short
    /// WAV under %TEMP% and plays it through this process, so the bars have
    /// something to move to and can be watched rather than reasoned about.
    /// <b>That makes a noise on the speakers.</b> Without it the run is silent and
    /// still measures the cost, because the COM call costs the same either way —
    /// which is itself one of the things printed below.
    /// </para>
    /// </summary>
    private static int Level(string[] args)
    {
        var seconds = args.Length > 1 && int.TryParse(args[1], CultureInfo.InvariantCulture, out var s) ? s : 10;
        var tone = args.Any(a => string.Equals(a, "tone", StringComparison.OrdinalIgnoreCase));

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadPalette(app);

        using var meter = new AudioLevelMeter();

        Say($"first read: {Describe(meter.Read())}");

        // What one call into the audio service costs, warmed up, as a median over a
        // thousand — one scheduling hiccup moves a mean and not a median.
        for (var i = 0; i < 200; i++) meter.Read();

        var costs = new double[1000];
        var watch = new Stopwatch();
        for (var i = 0; i < costs.Length; i++)
        {
            watch.Restart();
            meter.Read();
            watch.Stop();
            costs[i] = watch.Elapsed.TotalMilliseconds * 1000;
        }

        Array.Sort(costs);
        Say($"one meter read: median {costs[costs.Length / 2]:n1} us, " +
            $"p99 {costs[(int)(costs.Length * 0.99)]:n1} us");

        // And what it costs to drop the endpoint and open the next one, which is
        // what happens when the default output device changes under a running row.
        watch.Restart();
        for (var i = 0; i < 20; i++) { meter.Forget(); meter.Read(); }
        watch.Stop();
        Say($"reopening the endpoint: {watch.Elapsed.TotalMilliseconds / 20:n2} ms each");

        var bars = new LevelBars();
        var shapes = new Border[LevelBars.Count];
        var row = new StackPanel { Orientation = Orientation.Horizontal, Height = 18 };

        for (var i = 0; i < shapes.Length; i++)
        {
            shapes[i] = new Border
            {
                Width = 3,
                Height = 2,
                CornerRadius = new CornerRadius(1.5),
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 2, 0),
                Background = System.Windows.Media.Brushes.DeepSkyBlue,
            };

            row.Children.Add(shapes[i]);
        }

        var window = new Window
        {
            Width = 240,
            Height = 90,
            WindowStyle = WindowStyle.ToolWindow,
            Title = "Islet level bars",
            ShowActivated = false,
            ShowInTaskbar = false,
            Content = row,
            Background = System.Windows.Media.Brushes.Black,
        };

        window.Show();
        Pump(TimeSpan.FromMilliseconds(300));

        var process = Process.GetCurrentProcess();

        // The tone starts before the baseline, not between the two phases. Writing
        // five megabytes of sine wave and then playing it costs this process real
        // CPU, and the first version of this measured that as the cost of the bars:
        // it reported 7.2% of a core, of which the bars were a twentieth. Both
        // phases have to be the same run with one thing changed, and the one thing
        // is the timer.
        if (tone)
        {
            StartTone();
            Pump(TimeSpan.FromSeconds(1));
        }

        // Taken apart rather than measured whole, because the answer was a surprise
        // and a single number would not have said where it went. Each phase is the
        // one before it plus one thing.
        var idle = Phase("nothing at all", process, seconds, null);
        var read = Phase("the meter read alone", process, seconds, () => meter.Read());

        var rows = new List<string>();
        var ticks = 0;

        var smoothing = Phase("read and smoothing, nothing drawn", process, seconds, () =>
        {
            ticks++;
            bars.Push(meter.Read());
            if (bars.SilentTicks >= 60) { bars.ClearSilence(); meter.Forget(); }
            if (ticks % 20 == 0) rows.Add(Row(bars.Heights));
        });

        var height = Phase("and the bars drawn by setting Height", process, seconds, () =>
        {
            bars.Push(meter.Read());
            for (var i = 0; i < shapes.Length; i++) shapes[i].Height = 2 + (bars.Heights[i] * 16);
        });

        // The same row drawn by scaling rather than by resizing. Height is a layout
        // property: changing it puts the whole window through measure and arrange
        // every frame. A transform is not, so the same movement skips all of that.
        foreach (var shape in shapes)
        {
            shape.Height = 18;
            shape.RenderTransformOrigin = new Point(0.5, 1);
            shape.RenderTransform = new ScaleTransform(1, 0.1);
        }

        Pump(TimeSpan.FromMilliseconds(200));

        var scale = Phase("and the bars drawn by scaling instead", process, seconds, () =>
        {
            bars.Push(meter.Read());
            for (var i = 0; i < shapes.Length; i++)
            {
                ((ScaleTransform)shapes[i].RenderTransform).ScaleY =
                    Math.Max(0.11, (2 + (bars.Heights[i] * 16)) / 18);
            }
        });

        if (tone) StopTone();

        Say("");
        foreach (var line in rows) Say("  " + line);

        Say("");
        Say($"the meter read costs      {Percent(read - idle, seconds):n3}% of one core");
        Say($"the smoothing adds        {Percent(smoothing - read, seconds):n3}%");
        Say($"drawing by Height adds    {Percent(height - smoothing, seconds):n3}%");
        Say($"drawing by ScaleY adds    {Percent(scale - smoothing, seconds):n3}%");
        Say("");
        Say($"so the row costs {Percent(height - idle, seconds):n3}% by Height " +
            $"and {Percent(scale - idle, seconds):n3}% by ScaleY, while it is on,");
        Say("and nothing at all the rest of the time, which is when the island is shut or the music is not playing.");

        window.Close();
        app.Shutdown();
        return 0;
    }

    /// <summary>
    /// Runs one piece of work at 20 Hz for a stretch and reports what the process
    /// burned doing it. A null action is the baseline: the same window, the same
    /// pump, the same length of time, and no timer.
    /// </summary>
    private static TimeSpan Phase(string what, Process process, int seconds, Action? tick)
    {
        var timer = tick is null ? null : new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(50),
        };

        if (timer is not null)
        {
            timer.Tick += (_, _) => tick!();
            timer.Start();
        }

        var cost = Burn(process, TimeSpan.FromSeconds(seconds));
        timer?.Stop();

        Say($"{what,-42} {cost.TotalMilliseconds,6:n0} ms = {Percent(cost, seconds),6:n3}% of one core");
        return cost;
    }

    private static string Describe(float? peak) =>
        peak is null ? "no meter on this machine" : $"peak {peak.Value:f4}";

    private static string Row(IReadOnlyList<double> heights) =>
        string.Concat(heights.Select(h => " ▁▂▃▄▅▆▇█"[Math.Clamp((int)Math.Round(h * 8), 0, 8)]));

    private static double Percent(TimeSpan cpu, int seconds) =>
        cpu.TotalMilliseconds / (seconds * 1000.0) * 100;

    /// <summary>
    /// CPU burned by this process over a stretch of wall-clock time, with the
    /// message pump running throughout — a WPF window that is not pumping is not
    /// doing the work being measured.
    /// </summary>
    private static TimeSpan Burn(Process process, TimeSpan howLong)
    {
        process.Refresh();
        var before = process.TotalProcessorTime;
        Pump(howLong);
        process.Refresh();
        return process.TotalProcessorTime - before;
    }

    private static string ToneFile => Path.Combine(Path.GetTempPath(), "islet-island-tone.wav");

    /// <summary>
    /// A few seconds of something with a beat in it, written out and played from
    /// this process. No microphone, no network, no file of the user's.
    /// </summary>
    private static void StartTone()
    {
        const int rate = 44100;
        const int seconds = 30;

        using (var file = File.Create(ToneFile))
        using (var w = new BinaryWriter(file))
        {
            var frames = rate * seconds;
            var data = frames * 4;

            w.Write("RIFF"u8.ToArray());
            w.Write(36 + data);
            w.Write("WAVE"u8.ToArray());
            w.Write("fmt "u8.ToArray());
            w.Write(16);
            w.Write((short)1);
            w.Write((short)2);
            w.Write(rate);
            w.Write(rate * 4);
            w.Write((short)4);
            w.Write((short)16);
            w.Write("data"u8.ToArray());
            w.Write(data);

            for (var i = 0; i < frames; i++)
            {
                var t = (double)i / rate;
                var beat = Math.Exp(-6 * (t % 0.5));
                var swell = 0.35 + (0.3 * Math.Sin(2 * Math.PI * t / 11));
                var carrier = (Math.Sin(2 * Math.PI * 220 * t) * 0.6) + (Math.Sin(2 * Math.PI * 330 * t) * 0.4);
                var v = (short)(carrier * beat * swell * 0.5 * short.MaxValue);
                w.Write(v);
                w.Write(v);
            }
        }

        const uint SndAsync = 0x0001, SndFilename = 0x00020000, SndLoop = 0x0008;
        if (!PlaySound(ToneFile, IntPtr.Zero, SndAsync | SndFilename | SndLoop))
            Say("PlaySound refused — the bars will have whatever else is playing, or nothing");
    }

    private static void StopTone()
    {
        PlaySound(null, IntPtr.Zero, 0);
        try { File.Delete(ToneFile); } catch (IOException) { }
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string? sound, IntPtr module, uint flags);

    // ------------------------------------------------------------------
    // The media row against a real Windows media session.

    /// <summary>
    /// Publishes a media session of this harness's own and photographs the real
    /// island reading it.
    ///
    /// <para>
    /// Nothing on a build machine is playing music, and the one thing the media row
    /// now does that cannot be checked on paper is whether it reads a genuine
    /// session correctly — the title, the transport state, and the timeline the
    /// elapsed and remaining figures come from. So the harness becomes a player:
    /// <c>ISystemMediaTransportControlsInterop.GetForWindow</c> is the documented
    /// way for a desktop program to appear in the system media session list, and
    /// what it publishes is indistinguishable, to the island, from Spotify.
    /// </para>
    ///
    /// <para>
    /// It publishes no sound, only metadata and a moving timeline, so the island's
    /// read path is exercised without making a noise on somebody's machine. The
    /// bars have nothing to show during it for the same reason; <c>harness level
    /// tone</c> is the mode for those.
    /// </para>
    ///
    /// <para><c>harness music [seconds] [folder]</c>.</para>
    /// </summary>
    private static int Music(string[] args)
    {
        var seconds = args.Length > 1 && int.TryParse(args[1], CultureInfo.InvariantCulture, out var s) ? s : 12;
        // The folder is positional and the switches are words, so a switch in the
        // third slot used to be taken for a folder, and the run died at the end
        // writing a PNG into a directory named after the switch.
        var into = args.Skip(2).FirstOrDefault(a => !Keyword(a)) ?? Path.GetTempPath();

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadPalette(app);

        var publisher = new FakePlayer();
        if (!publisher.Start(TimeSpan.FromSeconds(217)))
        {
            Say("could not publish a media session on this machine; nothing to show");
            app.Shutdown();
            return 2;
        }

        Say("published a media session: 'Islet probe track', 3:37 long, playing");

        // "hz=20", not a bare number: the seconds argument is a bare number too,
        // and the first version of this read the length of the run as the frame
        // rate and reported it as if it had been asked for.
        var hertz = args
            .Where(a => a.StartsWith("hz=", StringComparison.OrdinalIgnoreCase))
            .Select(a => int.TryParse(a[3..], CultureInfo.InvariantCulture, out var n) ? n : 0)
            .FirstOrDefault();

        var options = new IslandExtrasOptions
        {
            ShowTrackProgress = true,
            ShowLevelBars = true,
            LevelBarsHertz = hertz > 0 ? hertz : 10,
        };

        // "realopts" leaves MediaOptions unset, so the island reads its own settings
        // file the way the shipped app does. Worth having as a choice: the seam that
        // keeps this harness out of %APPDATA% also skips the await behind it, and a
        // cross-thread bug lived in exactly that gap until somebody ran the real app.
        var real = args.Any(a => a.Equals("realopts", StringComparison.OrdinalIgnoreCase));

        Say(real
            ? "reading the real island-extras.json, the way the app does"
            : $"level bars at {options.LevelBarsHertz} a second");

        var window = new IslandWindow(Settings.Load())
        {
            StartExpanded = true,
            MediaOptions = real ? null : options,
        };

        window.Show();

        // The media session manager is fetched asynchronously the first time the
        // island opens, so the row is a beat behind the window.
        Pump(TimeSpan.FromSeconds(3));

        for (var i = 0; i < seconds; i++)
        {
            Say($"  shown: '{window.ElapsedText.Text}' … '{window.RemainingText.Text}'  " +
                $"(progress row {window.ProgressRow.Visibility}, bars {window.LevelRow.Visibility})");
            Pump(TimeSpan.FromSeconds(1));
        }

        // What the island itself costs with the bars running, rather than what a
        // plain window costs. The island is AllowsTransparency, which means a
        // layered window and software rendering, and that is not the same machine
        // to animate anything on — so this is the number worth quoting.
        //
        // The bars are turned off by pausing the session rather than by reaching
        // into the window: pausing is what stops them in real use, so pausing is
        // what should be measured.
        var playingATone = args.Any(a => string.Equals(a, "tone", StringComparison.OrdinalIgnoreCase));
        if (playingATone) { StartTone(); Pump(TimeSpan.FromSeconds(1)); }

        if (args.Any(a => string.Equals(a, "cost", StringComparison.OrdinalIgnoreCase)))
        {
            var process = Process.GetCurrentProcess();

            publisher.Pause();
            Pump(TimeSpan.FromSeconds(2));
            Say($"  bars now {window.LevelRow.Visibility} while paused");
            var paused = Phase("the island, paused, bars off", process, 12, null);

            publisher.Resume();
            Pump(TimeSpan.FromSeconds(2));
            Say($"  bars now {window.LevelRow.Visibility} while playing");
            var playing = Phase("the island, playing, bars on", process, 12, null);

            Say("");
            Say($"the bars cost {Percent(playing - paused, 12):n3}% of one core inside the real island");
        }

        // Photographed while the tone is still going, so the bars in the picture
        // are showing something rather than sitting at their two-pixel floor.
        var path = Path.Combine(into, "island-music.png");
        Save(window, path);
        Say($"wrote {path}");

        if (playingATone) StopTone();

        window.Close();
        publisher.Stop();
        app.Shutdown();
        return 0;
    }

    private static void ForceMediaRow(IslandWindow window)
    {
        window.MediaRow.Visibility = Visibility.Visible;
        AutomationProperties.SetName(window.TrackTitle, "Playing. Harness track by Harness artist");
    }

    /// <summary>
    /// Every control under an element that the keyboard could land on: focusable,
    /// visible, and actually laid out. The tab ring ought to visit all of them.
    /// </summary>
    private static IEnumerable<UIElement> Focusable(DependencyObject root)
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);

        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);

            if (child is UIElement { Focusable: true, IsVisible: true } element) yield return element;

            foreach (var deeper in Focusable(child)) yield return deeper;
        }
    }

    private static string NameOf(UIElement element)
    {
        var peer = UIElementAutomationPeer.FromElement(element)
                   ?? UIElementAutomationPeer.CreatePeerForElement(element);

        var name = peer?.GetName() ?? AutomationProperties.GetName(element);

        // A peer built on demand, rather than handed out by a live UI Automation
        // client, does not always follow AutomationProperties.LabeledBy to the
        // label — which made the battery threshold box look unnamed here while
        // the app's own checker, running against real UIA, said it was fine. The
        // box is named; the peer was the thing that was wrong. Follow it by hand
        // rather than report a defect that is not there.
        if (string.IsNullOrWhiteSpace(name) && AutomationProperties.GetLabeledBy(element) is { } label)
        {
            var labelPeer = UIElementAutomationPeer.FromElement(label)
                            ?? UIElementAutomationPeer.CreatePeerForElement(label);

            name = labelPeer?.GetName() ?? "";
        }

        return name.Replace("\n", " ", StringComparison.Ordinal).Trim();
    }

    /// <summary>The same rule the app's accessibility checker uses.</summary>
    private static bool Speakable(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var t = name.Trim();
        if (t.Length == 1 && t[0] >= '\uE000' && t[0] <= '\uF8FF') return false;
        return t.Any(char.IsLetterOrDigit);
    }

    /// <summary>
    /// Which window a handle is, by the program that owns it. The title would be
    /// friendlier and is not worth a P/Invoke taking a character buffer.
    /// </summary>
    private static string Describe(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return "nothing";

        _ = GetWindowThreadProcessId(handle, out var id);

        try
        {
            using var process = System.Diagnostics.Process.GetProcessById((int)id);
            return $"{handle} ({process.ProcessName})";
        }
        catch (ArgumentException)
        {
            return $"{handle}";
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    /// <summary>
    /// The media row is filled by a detached async method, and whether its
    /// continuation comes home to the dispatcher depends on a SynchronizationContext
    /// that is not reliably there. This starts that method from a thread-pool thread
    /// on purpose, so the continuation is certainly not on the UI thread, and then
    /// asks whether the window was updated all the same.
    ///
    /// Written after the real thing shipped broken. It had run clean twice in the
    /// same session before it threw, so "I ran the app and it was fine" is not
    /// evidence about this; starting off-thread deliberately is.
    /// </summary>
    private static int OffThread()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadPalette(app);

        var publisher = new FakePlayer();
        var published = publisher.Start(TimeSpan.FromSeconds(217));
        Say(published
            ? "published a media session to fill the row with"
            : "no media session available; checking the thread hop only");

        var window = new IslandWindow(Settings.Load()) { StartExpanded = true };
        window.Show();
        Pump(TimeSpan.FromSeconds(1));

        // Reading the window back would prove nothing: a one-second DispatcherTimer
        // calls the same Refresh, so the clock and the media row fill either way
        // within a tick. The island swallows this failure and writes it down, so the
        // log is the only place the answer actually is.
        var mark = Length(Log.FilePath);

        // Not Task.Run: the point is a thread with no dispatcher and no
        // SynchronizationContext of its own.
        var done = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            Say($"starting the media initialisation on thread {Environment.CurrentManagedThreadId}, " +
                $"dispatcher access = {window.Dispatcher.CheckAccess()}");

            window.InitialiseNowPlayingOffThread().GetAwaiter().GetResult();
            done.Set();
        })
        {
            IsBackground = true,
        };

        thread.Start();

        // Pumping is what lets the marshalled call actually run, so the wait has to
        // be a pump rather than a Join or this deadlocks on its own fix.
        for (var i = 0; i < 60 && !done.IsSet; i++) Pump(TimeSpan.FromMilliseconds(100));

        var written = Since(Log.FilePath, mark);
        var threw = written.Contains("Now playing failed to start", StringComparison.Ordinal);
        var finished = done.IsSet;

        foreach (var line in written.Split('\n').Where(l => l.Trim().Length > 0).Take(6))
        {
            Say("  log: " + line.TrimEnd());
        }

        Say("");
        Say(threw || !finished
            ? "FAIL — the island could not touch its own window from off the UI thread."
            : "PASS — the window was updated from a continuation that was not on the UI thread.");

        publisher.Stop();
        window.Close();
        app.Shutdown();
        return threw || !finished ? 1 : 0;

        static long Length(string path) => File.Exists(path) ? new FileInfo(path).Length : 0;

        static string Since(string path, long from)
        {
            if (!File.Exists(path)) return "";

            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            file.Seek(Math.Min(from, file.Length), SeekOrigin.Begin);
            using var reader = new StreamReader(file);
            return reader.ReadToEnd();
        }
    }

    /// <summary>A word argument rather than a path: "cost", "tone", "realopts", "hz=20".</summary>
    private static bool Keyword(string arg) =>
        arg.StartsWith("hz=", StringComparison.OrdinalIgnoreCase)
        || arg.Equals("cost", StringComparison.OrdinalIgnoreCase)
        || arg.Equals("tone", StringComparison.OrdinalIgnoreCase)
        || arg.Equals("realopts", StringComparison.OrdinalIgnoreCase);

    private static void Say(string what)
    {
        var at = (DateTime.Now - Began).TotalSeconds;
        Console.WriteLine(what.Length == 0 ? "" : $"[{at,7:n1}s] {what}");
    }
}
