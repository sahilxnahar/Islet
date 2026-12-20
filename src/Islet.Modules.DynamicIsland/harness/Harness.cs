// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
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
internal static class Harness
{
    private static readonly DateTime Began = DateTime.Now;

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
        var view = new IslandSettingsView(settings, () => { });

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
                VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Disabled,
            },
        };

        host.Show();
        Pump(TimeSpan.FromMilliseconds(800));

        var path = Path.Combine(into, "island-settings.png");
        Save(host, path);
        Say($"wrote {path}");
        Say("every StaticResource on the page resolved, or this would have thrown.");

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

        var notice = string.IsNullOrEmpty(file)
            ? new IslandNotice("\uE8BE", "Arc Mouse", "Battery 12% — nearly out")
            : new IslandNotice("\uE896", Path.GetFileName(file),
                DownloadWatcher.Describe(new FileInfo(file).Length)) { FilePath = file };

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

            var path = Path.Combine(into, $"island-notice-{(expanded ? "expanded" : "pill")}.png");
            Save(window, path);
            Say($"wrote {path}");

            window.Close();
            Pump(TimeSpan.FromMilliseconds(100));
        }

        app.Shutdown();
        return 0;
    }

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
    private static void LoadPalette(Application app)
    {
        // Up out of harness\bin\Release\<tfm>\ to the repository, then across.
        var here = AppContext.BaseDirectory;
        var palette = Path.GetFullPath(Path.Combine(here, @"..\..\..\..\..\Islet.App\Theme.Dark.xaml"));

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
    private static void Save(Window window, string path)
    {
        var width = (int)Math.Ceiling(window.Width);
        var height = (int)Math.Ceiling(window.Height);

        var backdrop = new System.Windows.Media.DrawingVisual();
        using (var context = backdrop.RenderOpen())
        {
            context.DrawRectangle(
                new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1E, 0x24, 0x2C)),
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
        Console.WriteLine("  harness shot [file] [folder]           render the island with a notice on it");
        Console.WriteLine("  harness batterywarn [pct] [seconds]    the real battery chain, threshold forced");
        Console.WriteLine("  harness settings [folder]              render the settings page offscreen");
        return 1;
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

    private static void Say(string what)
    {
        var at = (DateTime.Now - Began).TotalSeconds;
        Console.WriteLine(what.Length == 0 ? "" : $"[{at,7:n1}s] {what}");
    }
}
