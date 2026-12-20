// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.MenuBar;

namespace Islet.Modules.MenuBar.Preview;

/// <summary>
/// Puts the real menu bar on the real screen and photographs it.
///
/// Not a test and not shipped: a way to answer "what does this actually look
/// like" without building the whole suite, which matters here because several
/// people work in this repository at once and Islet.exe is usually already
/// running. It hosts the genuine <see cref="MenuBarWindow"/> with the genuine
/// theme dictionary, so what comes out is what the user would see.
///
/// It writes the options file it needs and puts the previous one back when it
/// exits, so running it does not quietly rearrange somebody's menu bar.
///
///   dotnet run --project preview -- all       every readout switched on
///   dotnet run --project preview -- default   the shipped set
///   dotnet run --project preview -- split     every readout, split, with bars
/// </summary>
internal static class Preview
{
    private static string _backup = string.Empty;
    private static bool _hadFile;

    [STAThread]
    private static int Main(string[] args)
    {
        var mode = args.Length > 0 ? args[0] : "all";
        var output = Path.Combine(Path.GetTempPath(), $"islet-menubar-{mode}.png");

        // measure <seconds> <duration>: hold the bar at that tick rate with every
        // readout on and report what it cost, so the figure in the settings page
        // is a measurement rather than a guess.
        var measuring = mode == "measure";
        var rate = measuring && args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 1;
        var seconds = measuring && args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 60;

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadTheme(app);

        // names: build the settings page for real and ask every control the
        // keyboard can reach what a screen reader would call it. Most of that
        // page is generated, a row per readout, so the question cannot be
        // answered by reading the XAML.
        if (mode == "names") return Names(app);

        var settings = Settings.Load();
        StashOptions();
        WriteOptions(measuring ? "all" : mode, rate);

        var window = new MenuBarWindow(settings);
        window.Show();

        if (measuring)
        {
            Measure(app, window, rate, seconds);
            app.Run();
            return 0;
        }

        // Long enough for nvidia-smi's cold start, the first network rate, the
        // thermal zone and the Bluetooth sweep to have all answered at least once.
        var wait = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(10),
        };

        wait.Tick += (_, _) =>
        {
            wait.Stop();

            try
            {
                Capture(window, output);
                Console.WriteLine("Wrote " + output);
            }
            catch (Exception ex)
            {
                Console.WriteLine("Capture failed: " + ex.Message);
            }

            window.Close();
            RestoreOptions();
            app.Shutdown();
        };

        wait.Start();
        app.Run();
        return 0;
    }

    /// <summary>
    /// The app's own palette and its own styles, loaded from the files rather
    /// than copied. The palette has to be merged first: the styles refer to keys
    /// that live in it.
    /// </summary>
    private static void LoadTheme(Application app)
    {
        var root = AppContext.BaseDirectory;

        for (var i = 0; i < 8 && root is not null; i++)
        {
            var folder = Path.Combine(root, "src", "Islet.App");

            if (File.Exists(Path.Combine(folder, "Theme.Dark.xaml")))
            {
                foreach (var file in new[] { "Theme.Dark.xaml", "Theme.xaml" })
                {
                    using var stream = File.OpenRead(Path.Combine(folder, file));

                    if (XamlReader.Load(stream) is ResourceDictionary dictionary)
                    {
                        app.Resources.MergedDictionaries.Add(dictionary);
                    }
                }

                return;
            }

            root = Path.GetDirectoryName(root.TrimEnd(Path.DirectorySeparatorChar));
        }

        Console.WriteLine("Theme.Dark.xaml not found; the bar will draw with fallback colours.");
    }

    // ------------------------------------------------------------------
    // names: what a screen reader would announce
    // ------------------------------------------------------------------

    /// <summary>
    /// Builds the real settings page and asks every control the keyboard can
    /// reach what a screen reader would call it, by the same rule the app-wide
    /// accessibility check uses: a name is no name at all if it is empty, if it
    /// is one private-use glyph from an icon font, or if it holds no letter or
    /// digit. Reading the XAML cannot answer this, because most of that page is
    /// generated — a row of three nameless controls per readout.
    ///
    /// Exits non-zero if anything fails, so this is a check and not a report.
    /// </summary>
    private static int Names(Application app)
    {
        StashOptions();

        var failures = 0;

        try
        {
            // The page writes the options file when something on it changes, and
            // nothing here changes anything; the stash above is the belt to that
            // brace, and the user's own bar is left exactly as it was.
            var view = new MenuBarSettingsView(Settings.Load(), () => { });

            var window = new Window
            {
                Width = 900,
                Height = 760,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -5000,
                Top = -5000,
                Content = new ScrollViewer { Content = view },
            };

            window.Show();
            window.UpdateLayout();

            // The whole peer tree is built first, before a single name is read.
            // A control that takes its name from a label finds that label's peer
            // and no other way, so asking one control in isolation would report
            // a label that works under Narrator as missing.
            var peers = new List<AutomationPeer>();
            Collect(UIElementAutomationPeer.CreatePeerForElement(view), peers);

            foreach (var peer in peers)
            {
                var type = peer.GetAutomationControlType();

                if (!Interesting.Contains(type)) continue;
                if (!peer.IsKeyboardFocusable()) continue;

                var kind = type.ToString();
                var name = peer.GetName();

                if (Speakable(name))
                {
                    Console.WriteLine($"  ok    {kind,-10} {name}");
                }
                else
                {
                    failures++;
                    Console.WriteLine($"  FAIL  {kind,-10} {(name.Length > 0 ? $"\"{name}\"" : "(no name)")}");
                }
            }

            window.Close();
        }
        finally
        {
            RestoreOptions();
        }

        Console.WriteLine(failures == 0
            ? "\nEvery control on the menu bar's settings page has a name a screen reader can say."
            : $"\n{failures} control(s) a screen reader cannot announce.");

        app.Shutdown();
        return failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// The kinds a person tabs to and acts on, as the app-wide check lists them.
    /// </summary>
    private static readonly AutomationControlType[] Interesting =
    [
        AutomationControlType.Button,
        AutomationControlType.CheckBox,
        AutomationControlType.ComboBox,
        AutomationControlType.Edit,
        AutomationControlType.Slider,
        AutomationControlType.List,
        AutomationControlType.RadioButton,
        AutomationControlType.Hyperlink,
    ];

    /// <summary>
    /// The automation tree as a screen reader walks it. A collapsed control —
    /// the clock has no threshold to set — has no peer and is not in it.
    /// </summary>
    private static void Collect(AutomationPeer? peer, List<AutomationPeer> into)
    {
        if (peer is null) return;

        into.Add(peer);

        foreach (var child in peer.GetChildren() ?? [])
        {
            Collect(child, into);
        }
    }

    /// <summary>A name a screen reader can actually say.</summary>
    private static bool Speakable(string name)
    {
        var text = name.Trim();

        if (text.Length == 0) return false;
        if (text.Length == 1 && text[0] is >= '\uE000' and <= '\uF8FF') return false;

        return text.Any(char.IsLetterOrDigit);
    }

    private static void StashOptions()
    {
        _hadFile = File.Exists(MenuBarOptions.FilePath);
        if (_hadFile) _backup = File.ReadAllText(MenuBarOptions.FilePath);
    }

    private static void RestoreOptions()
    {
        if (_hadFile) AtomicFile.WriteAllText(MenuBarOptions.FilePath, _backup);
        else File.Delete(MenuBarOptions.FilePath);
    }

    /// <summary>
    /// Runs the bar for a while and reports what it cost.
    ///
    /// Process CPU time over a wall-clock window, which is the only figure worth
    /// quoting: a percentage of one core, and the same number divided by the
    /// core count for the share of the whole machine. A warm-up is discarded
    /// first so that JIT, the first nvidia-smi and the Bluetooth sweep do not
    /// land inside the measurement.
    /// </summary>
    private static void Measure(Application app, Window window, int rate, int seconds)
    {
        var self = System.Diagnostics.Process.GetCurrentProcess();
        const int WarmUpSeconds = 20;

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"Warming up {WarmUpSeconds}s at {rate}s, then measuring {seconds}s."));

        var warm = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(WarmUpSeconds),
        };

        warm.Tick += (_, _) =>
        {
            warm.Stop();

            var startCpu = self.TotalProcessorTime;
            var startAt = DateTime.UtcNow;

            var run = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromSeconds(seconds),
            };

            run.Tick += (_, _) =>
            {
                run.Stop();

                self.Refresh();
                var cpu = self.TotalProcessorTime - startCpu;
                var wall = DateTime.UtcNow - startAt;

                var ofOneCore = cpu.TotalSeconds / wall.TotalSeconds * 100;
                var ofMachine = ofOneCore / Environment.ProcessorCount;

                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"rate={rate}s  wall={wall.TotalSeconds:0.0}s  cpu={cpu.TotalMilliseconds:0}ms  " +
                    $"{ofOneCore:0.00}% of one core  {ofMachine:0.000}% of {Environment.ProcessorCount} cores"));

                window.Close();
                RestoreOptions();
                app.Shutdown();
            };

            run.Start();
        };

        warm.Start();
    }

    private static void WriteOptions(string mode, int rate = 1)
    {
        var options = new MenuBarOptions { Migrated = true, UpdateSeconds = rate };
        options.Sanitise();

        if (mode != "default")
        {
            foreach (var kind in Readouts.Offered) options.For(kind).Enabled = true;
        }

        if (mode == "split")
        {
            options.SplitMetrics = true;

            foreach (var kind in Readouts.Offered)
            {
                var settings = options.For(kind);
                if (settings.Show == ShowAs.Value && Readouts.ScaleFor(kind, options) > 0)
                    settings.Show = ShowAs.Both;
            }
        }

        options.Save();
    }

    /// <summary>
    /// A render of the window's own visual tree. The strip really is on screen
    /// while this runs — it has reserved its space from the desktop — but
    /// rendering the window is steadier than photographing the desktop and shows
    /// the same pixels.
    /// </summary>
    private static void Capture(Window window, string path)
    {
        window.UpdateLayout();

        var dpi = VisualTreeHelper.GetDpi(window);
        var width = (int)Math.Ceiling(window.ActualWidth * dpi.DpiScaleX);
        var height = (int)Math.Ceiling(window.ActualHeight * dpi.DpiScaleY);

        var bitmap = new RenderTargetBitmap(width, height, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY,
            PixelFormats.Pbgra32);

        bitmap.Render(window);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        using var file = File.Create(path);
        encoder.Save(file);

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"Rendered {width}x{height} at scale {dpi.DpiScaleX}"));
    }
}
