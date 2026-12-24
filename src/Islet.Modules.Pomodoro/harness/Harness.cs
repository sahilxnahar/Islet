// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.DynamicIsland;

namespace Islet.Modules.Pomodoro.Harness;

/// <summary>
/// A real island with a real focus timer on it.
///
/// The checks beside this module decide the cycle on paper, against an instant handed
/// in rather than read off the wall clock. That is the right way to check whether the
/// fourth block leads to the long break, and it says nothing whatever about whether
/// the countdown appears in the pill, whether the panel still looks like the island
/// with a row of buttons on it, or whether a block survives the window being closed.
/// Those are the three questions this answers, by putting the thing on a screen.
///
/// Nothing here writes to <c>%APPDATA%\Islet\pomodoro.json</c>: the lengths are
/// supplied to the module rather than read, so a one-minute focus block can be run on
/// a machine whose owner has theirs set to fifty. It does read the island's own
/// settings file, because the island does, and it does not write that either.
/// </summary>
internal static partial class Harness
{
    private static readonly DateTime Began = DateTime.Now;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        var mode = args.Length > 0 ? args[0].ToLowerInvariant() : "help";

        return mode switch
        {
            "live" => Live(args),
            "shot" => Shot(args),
            "survive" => Survive(),
            "settings" => SettingsShot(args),
            "quiet" => Quiet(),
            "hold" => Hold(),
            "recover" => Recover(),
            "languages" => Languages(args),
            _ => Help(),
        };
    }

    private static int Help()
    {
        Console.WriteLine("Usage:");
        Console.WriteLine("  harness live [seconds]        a real island on the screen, with a focus block running");
        Console.WriteLine("  harness shot [folder]         render the pill and the panel, mid-block and on a break");
        Console.WriteLine("  harness survive               close the island mid-block and prove the block carried on");
        Console.WriteLine("  harness settings [folder]     render the settings page offscreen, against the real theme");
        Console.WriteLine("  harness quiet                 real Do Not Disturb, through a block, a pause and a stop");
        Console.WriteLine("  harness hold                  start a silenced block and wait to be killed");
        Console.WriteLine("  harness recover               what the next start does about a run that was killed");
        Console.WriteLine("  harness languages <folder>    the settings page and the notices in every language");
        return 1;
    }

    /// <summary>
    /// One-minute blocks, so that a focus block, its end and the break that follows
    /// all fit inside a session somebody is willing to sit and watch. The lengths are
    /// whole minutes in the settings file and there is no reason to make them
    /// anything else for a person; one minute is simply the shortest the file can say.
    /// </summary>
    private static PomodoroOptions Quick() => new()
    {
        FocusMinutes = 1,
        ShortBreakMinutes = 1,
        LongBreakMinutes = 1,
        BlocksBeforeLongBreak = 4,
        AutoStartBreaks = true,
        AutoStartFocus = false,

        // Off, so the other modes leave the real Do Not Disturb alone.
        SilenceNotifications = false,
    };

    private static PomodoroModule StartQuiet()
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        var options = Quick();
        options.SilenceNotifications = true;

        var module = new PomodoroModule { SuppliedOptions = options };
        module.Start();
        return module;
    }

    private static string Windows() => new WindowsQuietSwitch().Read()?.Split('.')[^1] ?? "(no answer)";

    /// <summary>
    /// The one mode that changes a Windows setting. It ends with it as it was found,
    /// and exits non-zero if any step did not do what it should.
    /// </summary>
    private static int Quiet()
    {
        var before = Windows();
        var module = StartQuiet();
        var ok = true;

        void Step(string what, Action act, string expected)
        {
            act();
            Pump(TimeSpan.FromSeconds(1.5));
            var now = Windows();
            ok &= now == expected;
            Say($"{what,-22} {now}{(now == expected ? "" : $"   WRONG, expected {expected}")}");
        }

        Step("before", () => { }, before);
        Step("focus block started", module.Toggle, "PriorityOnly");
        Step("held", module.Toggle, before);
        Step("carried on", module.Toggle, "PriorityOnly");
        Step("module stopped", module.Stop, before);

        return ok ? 0 : 1;
    }

    private static int Hold()
    {
        StartQuiet().Toggle();
        Pump(TimeSpan.FromSeconds(1));
        Say($"holding: {Windows()}");
        Pump(TimeSpan.FromSeconds(40));
        return 1;
    }

    private static int Recover()
    {
        Say($"found:  {Windows()}");
        DoNotDisturb.Shared.RecoverIfInterrupted();
        Say($"now:    {Windows()}");
        return 0;
    }

    /// <summary>
    /// Puts a real island on the real screen with a block counting down in it, and
    /// leaves it there.
    ///
    /// This is the mode that gets photographed. An offscreen render proves the layout
    /// and nothing about whether the thing is actually on the screen, which is the
    /// claim worth checking.
    /// </summary>
    private static int Live(string[] args)
    {
        var seconds = args.Length > 1 && int.TryParse(args[1], CultureInfo.InvariantCulture, out var s) ? s : 150;

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadPalette(app);

        var settings = Settings.Load();
        var window = new IslandWindow(settings);
        window.Show();

        var module = new PomodoroModule { SuppliedOptions = Quick() };
        module.Start();

        // After the island is up, so that the first reading lands on a window that
        // has laid itself out once.
        var kick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        kick.Tick += (_, _) =>
        {
            kick.Stop();
            module.Toggle();
            Say("focus block started: one minute, then a one-minute break.");
        };
        kick.Start();

        var watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        watch.Tick += (_, _) =>
        {
            var state = IslandTimer.State;
            Say(state.IsRunning
                ? $"{state.Label,-10} {state.Clock,7}  {(state.IsPaused ? "held" : "running")}  ({state.CompletedBlocks} done)"
                : "nothing running");
        };
        watch.Start();

        // "open" opens the panel part-way through and leaves it open. A pointer is the
        // usual way in and there is no pointer in a harness; this is the same call
        // the MouseEnter handler makes. Off by default, because the pill is the thing
        // that is on screen all day and the panel covers it up.
        if (args.Any(a => a.Equals("open", StringComparison.OrdinalIgnoreCase)))
        {
            var show = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
            show.Tick += (_, _) =>
            {
                show.Stop();
                window.DriveExpanded(true);
                Say("panel opened, and held open.");
            };
            show.Start();
        }

        Say($"island up for {seconds}s. Add \"open\" to have the panel open itself.");

        var stop = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        stop.Tick += (_, _) =>
        {
            stop.Stop();
            watch.Stop();
            module.Stop();
            window.Close();
            app.Shutdown();
        };
        stop.Start();

        app.Run();
        return 0;
    }

    /// <summary>
    /// Renders the pill and the panel at four moments: mid-block, mid-break, held,
    /// and with nothing running.
    ///
    /// Not a substitute for <c>live</c>. It proves the layout, the wording and the
    /// figures; it cannot prove that the pill is on the screen or that the open
    /// animation is clean, and the README says so rather than pretending otherwise.
    /// </summary>
    private static int Shot(string[] args)
    {
        var into = args.Length > 1 ? args[1] : Path.GetTempPath();
        Directory.CreateDirectory(into);

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadPalette(app);

        var settings = Settings.Load();
        var module = new PomodoroModule { SuppliedOptions = Quick() };
        module.Start();

        // A focus block, two thirds of the way through. The timer's own clock is the
        // real one, so the wait is real: the island is being photographed reading
        // what it would actually read.
        module.Toggle();

        foreach (var (name, expanded, wait) in new[]
                 {
                     ("focus-pill", false, 3),
                     ("focus-panel", true, 1),
                 })
        {
            Shoot(settings, into, name, expanded, wait);
        }

        // Held, which is the state the pill deliberately says nothing about.
        IslandTimer.Send(IslandTimerCommand.Pause);
        Shoot(settings, into, "held-panel", expanded: true, waitSeconds: 0);

        IslandTimer.Send(IslandTimerCommand.StartOrResume);

        // Skip into the break rather than waiting a minute for it.
        IslandTimer.Send(IslandTimerCommand.Skip);
        Shoot(settings, into, "break-pill", expanded: false, waitSeconds: 2);
        Shoot(settings, into, "break-panel", expanded: true, waitSeconds: 0);

        // What the island does when a block ends: the notice pill, the same one a
        // finished download gets. Announced directly rather than by sitting through a
        // whole block — this is the call the module makes, and the island cannot tell
        // the difference.
        ShootNotice(settings, into);

        IslandTimer.Send(IslandTimerCommand.Stop);
        Shoot(settings, into, "idle-panel", expanded: true, waitSeconds: 0);
        Shoot(settings, into, "idle-pill", expanded: false, waitSeconds: 0);

        module.Stop();
        app.Shutdown();
        return 0;
    }

    private static void Shoot(Settings settings, string into, string name, bool expanded, int waitSeconds)
    {
        var window = new IslandWindow(settings) { StartExpanded = expanded };
        window.Show();

        // Long enough for the open animation to have finished — the longest of them
        // is 340ms — and for however much of the block this picture is meant to show.
        Pump(TimeSpan.FromMilliseconds(600 + (waitSeconds * 1000)));

        var path = Path.Combine(into, $"pomodoro-{name}.png");
        Save(window, path);

        var state = IslandTimer.State;
        Say($"wrote {path}  ({state.Label} {state.Clock}{(state.IsPaused ? ", held" : "")})");

        window.Close();
        Pump(TimeSpan.FromMilliseconds(120));
    }

    /// <summary>
    /// Photographs the island saying a block has ended, in the pill and in the panel.
    /// </summary>
    private static void ShootNotice(Settings settings, string into)
    {
        foreach (var expanded in new[] { false, true })
        {
            var window = new IslandWindow(settings) { StartExpanded = expanded };
            window.Show();
            Pump(TimeSpan.FromMilliseconds(600));

            IslandTimer.Announce(new IslandTimerAnnouncement(
                "\uE916", "Focus block done", "A 1-minute break has started."));

            Pump(TimeSpan.FromMilliseconds(700));

            var path = Path.Combine(into, $"pomodoro-said-{(expanded ? "panel" : "pill")}.png");
            Save(window, path);
            Say($"wrote {path}");

            window.Close();
            Pump(TimeSpan.FromMilliseconds(120));
        }
    }

    /// <summary>
    /// The claim that the block belongs to the module and not to the window, checked
    /// the only way it can be: close the window mid-block, open another, and see what
    /// the new one is given.
    ///
    /// This is exactly what applying the island's settings used to do on every
    /// change, and it is why the timer is where it is.
    /// </summary>
    private static int Survive()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        var settings = Settings.Load();
        var module = new PomodoroModule { SuppliedOptions = Quick() };
        module.Start();

        var first = new IslandWindow(settings);
        first.Show();
        Pump(TimeSpan.FromMilliseconds(400));

        module.Toggle();
        Pump(TimeSpan.FromSeconds(3));

        var before = IslandTimer.State;
        Say($"before the close: {before.Label} {before.Clock}");

        first.Close();
        Pump(TimeSpan.FromSeconds(3));

        var closed = IslandTimer.State;
        Say($"with no island at all: {closed.Label} {closed.Clock}");

        var second = new IslandWindow(settings);
        second.Show();
        Pump(TimeSpan.FromSeconds(2));

        var after = IslandTimer.State;
        Say($"after a new island:  {after.Label} {after.Clock}");

        second.Close();
        module.Stop();
        app.Shutdown();

        var ok = before.Phase == IslandTimerPhase.Focus
                 && closed.Phase == IslandTimerPhase.Focus
                 && after.Phase == IslandTimerPhase.Focus
                 && after.Remaining < closed.Remaining
                 && closed.Remaining < before.Remaining;

        Say(ok
            ? "the block ran straight through the window being closed and rebuilt."
            : "FAILED: the block did not survive the window.");

        return ok ? 0 : 1;
    }

    /// <summary>
    /// Renders the settings page offscreen, against the app's real theme.
    ///
    /// Worth its own mode for the reason the island's is: a mistyped
    /// <c>StaticResource</c> on a settings page is not a compile error and not a
    /// warning. It is an exception the first time somebody opens the page, in a
    /// released build, and this is the cheapest way to find out before they do.
    /// </summary>
    private static int SettingsShot(string[] args)
    {
        var into = args.Length > 1 ? args[1] : Path.GetTempPath();
        Directory.CreateDirectory(into);

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadPalette(app);
        LoadTheme(app);

        var view = new PomodoroSettingsView(new PomodoroOptions(), () => { });

        // A window, because a UserControl laid out on its own has no DPI, no
        // rendering context and no application resources reaching it.
        var host = new Window
        {
            Width = 560,
            Height = 760,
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

        var path = Path.Combine(into, "pomodoro-settings.png");
        Save(host, path);
        Say($"wrote {path}");
        Say("every StaticResource on the page resolved, or this would have thrown.");

        host.Close();
        Pump(TimeSpan.FromMilliseconds(100));
        app.Shutdown();
        return 0;
    }

    /// <summary>
    /// The app's own control styles — Card, Heading, Hint and the rest — which this
    /// page uses by name and which live in Islet.App rather than here.
    /// </summary>
    private static void LoadTheme(Application app)
    {
        var file = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, @"..\..\..\..\..\Islet.App\Theme.xaml"));

        if (!File.Exists(file))
        {
            Say($"no theme at {file} — the page will not resolve its styles");
            return;
        }

        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri(file, UriKind.Absolute),
        });
    }

    // ------------------------------------------------------------------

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
    /// Merges the app's real dark palette, read off disk.
    ///
    /// The island's chrome is all DynamicResource against brushes that live in
    /// Islet.App. Without them the render is text floating on nothing. Loaded from
    /// the file rather than through a project reference, because this module does not
    /// depend on the app and is not about to start. Same as the island's own harness.
    /// </summary>
    private static void LoadPalette(Application app)
    {
        // Up out of harness\bin\<config>\<tfm>\ to the repository, then across.
        var palette = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, @"..\..\..\..\..\Islet.App\Theme.Dark.xaml"));

        if (!File.Exists(palette))
        {
            Say($"no palette at {palette} — rendering without the island's colours");
            return;
        }

        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri(palette, UriKind.Absolute),
        });
    }

    /// <summary>
    /// Renders the window onto a dark backdrop. The island's own background is null
    /// so that clicks fall through it, which means a straight render is a pill
    /// floating on nothing.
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

        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static void Say(string what)
    {
        var at = (DateTime.Now - Began).TotalSeconds;
        Console.WriteLine(what.Length == 0 ? "" : $"[{at,7:n1}s] {what}");
    }
}
