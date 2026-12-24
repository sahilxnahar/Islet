// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Core;
using Islet.Modules.DynamicIsland;
using Islet.Modules.Pomodoro;
using Islet.Modules.Usage;

namespace Islet.Modules.Timers.Harness;

/// <summary>
/// Timers beside the other modules they share the screen with: the limit notice in the corner,
/// and a focus block on the island. Real windows, see-through and with nothing to click.
/// </summary>
internal static partial class Program
{
    private static void SeeThrough() =>
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(static (sender, _) => ((Window)sender).Opacity = 0));

    /// <summary>The limit notice and a reminder, in either order, growing and closing.</summary>
    private static void Corner()
    {
        SeeThrough();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadTheme(app, light: false);
        var module = new TimersModule { Bell = new Silent() };
        module.Start();

        var limit = Limit();
        Wait(0.3);
        module.Engine!.StartTimer(TimeSpan.FromSeconds(1), "One");
        Wait(1.5);
        var due = app.Windows.OfType<DueNotice>().Single();
        Check("a reminder opens beside a limit notice, not on it", Apart(limit, due), Where(limit, due));

        var before = Rect(due);
        limit.Close();
        Wait(0.3);
        Check("the limit notice goes, and the reminder stays under the hand", Rect(due) == before);
        limit = Limit();
        Wait(0.3);
        Check("the next limit notice takes the corner", Apart(limit, due) && Rect(limit).Bottom > Rect(due).Bottom, Where(limit, due));

        limit.Close();
        module.AnswerAll();
        Wait(0.3);
        module.Engine.StartTimer(TimeSpan.FromSeconds(1), "Two");
        Wait(1.5);
        due = app.Windows.OfType<DueNotice>().Single();
        limit = Limit();
        Wait(0.3);
        Check("and the other way round", Apart(limit, due) && Rect(limit).Bottom < Rect(due).Top, Where(limit, due));

        before = Rect(limit);
        module.Engine.StartTimer(TimeSpan.FromSeconds(1), "Three");
        Wait(1.5);
        Check("a second thing due makes the reminder taller, and the limit notice makes room",
            Apart(limit, due) && Rect(limit).Bottom < before.Bottom, Where(limit, due));

        var second = Limit();
        Wait(0.3);
        Check("two limits at once as well", Apart(limit, second) && Apart(second, due), Where(second, due));

        second.Close();
        limit.Close();
        module.AnswerAll();
        Wait(0.3);
        module.Stop();

        static Window Limit()
        {
            // Internal to a module this one knows nothing of, which is the point.
            var type = typeof(UsageModule).Assembly.GetType("Islet.Modules.Usage.LimitNotice", throwOnError: true)!;
            var window = (Window)Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic, null, ["Notepad", TimeSpan.FromHours(1)], null)!;
            window.Show();
            return window;
        }

        static Int32Rect Raw(Window window)
        {
            GetWindowRect(new WindowInteropHelper(window).Handle, out var r);
            return new Int32Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        }

        static Rect Rect(Window window) => new(Raw(window).X, Raw(window).Y, Raw(window).Width, Raw(window).Height);

        static bool Apart(Window a, Window b) => !Rect(a).IntersectsWith(Rect(b)) && Rect(a).Height > 60 && Rect(b).Height > 60;

        static string Where(Window a, Window b) => $"{Rect(a)} and {Rect(b)}";
    }

    /// <summary>A timer, a focus block and both on a real island, with its own buttons pressed.</summary>
    private static void OnTheIsland(string folder)
    {
        Directory.CreateDirectory(folder);
        SeeThrough();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        foreach (var light in (bool[])[false, true])
        {
            app.Resources.MergedDictionaries.Clear();
            LoadTheme(app, light);
            var name = light ? "light" : "dark";

            // The lengths are supplied, and nothing is silenced: the real ones would switch on Do Not Disturb.
            var focus = new PomodoroModule { SuppliedOptions = new PomodoroOptions { SilenceNotifications = false } };
            focus.Start();
            var module = new TimersModule { Bell = new Silent(), ShowsNotice = false };
            module.Start();
            var engine = module.Engine!;

            var island = new IslandWindow(Settings.Load()) { MediaOptions = new IslandExtrasOptions(), Opacity = 0, IsHitTestVisible = false };
            island.Show();
            Wait(0.5);

            engine.StartTimer(TimeSpan.FromMinutes(4), "Tea");
            Wait(2.2);
            var pill = island.PillTimer.Text;
            Check("the pill counts a timer down by itself", pill is "3:59" or "3:58", pill);
            Draw(island, folder, $"{name}-timer-pill");
            island.DriveExpanded(true);
            Wait(1.2);
            Check("the panel says which, with no Skip", island.PomodoroPhase.Text == "Tea" && island.PomodoroSkip.Visibility != Visibility.Visible);
            Check("and there is a way to the focus timer", Spoken(island.PomodoroNext) == "Show the next timer: Focus timer", Spoken(island.PomodoroNext));
            Draw(island, folder, $"{name}-timer-panel");

            Press(island.PomodoroPrimary);
            Check("Pause", engine.Book.Timers[0].IsHeld && Spoken(island.PomodoroPrimary) == "Carry on: Tea" && Spoken(island.PomodoroStop) == "Stop: Tea", Spoken(island.PomodoroPrimary));
            Draw(island, folder, $"{name}-timer-held-panel");
            Press(island.PomodoroPrimary);
            Check("Carry on, and no focus block started", !engine.Book.Timers[0].IsHeld && !focus.IsBlockRunning);

            Press(island.PomodoroNext);
            Check("the next one is the offer", (string)island.PomodoroPrimary.Content == "Start" && island.PomodoroTime.Text == "Focus timer");
            Press(island.PomodoroPrimary);
            Check("Start starts a focus block, and the timer goes on", focus.IsBlockRunning && !engine.Book.Timers[0].IsHeld && island.PomodoroPhase.Text == "Focus" && island.PomodoroSkip.IsVisible);
            Draw(island, folder, $"{name}-both-focus-panel");
            island.DriveExpanded(false);
            Wait(0.6);
            Check("closed, the pill has the one that ends first", island.PillTimer.Text.StartsWith("3:", StringComparison.Ordinal), island.PillTimer.Text);
            Draw(island, folder, $"{name}-both-pill");
            island.DriveExpanded(true);
            Wait(0.8);
            Check("and so does the panel", island.PomodoroPhase.Text == "Tea" && Spoken(island.PomodoroNext) == "Show the next timer: Focus", Spoken(island.PomodoroNext));
            Draw(island, folder, $"{name}-both-panel");

            Press(island.PomodoroStop);
            Check("Stop ends the timer", engine.Book.Timers.Count == 0 && focus.IsBlockRunning && island.PomodoroPhase.Text == "Focus");
            Press(island.PomodoroStop);
            Check("a second press at once does not end the focus block", focus.IsBlockRunning);
            Draw(island, folder, $"{name}-focus-panel");
            Check("alone again, it has no way round", island.PomodoroNext.Visibility != Visibility.Visible);

            engine.StartTimer(TimeSpan.FromHours(100) - TimeSpan.FromSeconds(1), "Take the washing out before it creases, and hang up the shirts");
            Press(island.PomodoroNext);
            Wait(0.3);
            Draw(island, folder, $"{name}-long-panel");
            Check("a long name ends before the buttons", Right(island.PomodoroPhase) <= Left(island.PomodoroNext), $"{Right(island.PomodoroPhase):0} and {Left(island.PomodoroNext):0}");
            Check("and is said in hours", AutomationProperties.GetName(island.PomodoroTime).EndsWith("100 hours left", StringComparison.Ordinal), AutomationProperties.GetName(island.PomodoroTime));

            // Applying the island's settings closes it and opens another.
            island.Close();
            Wait(1.2);
            island = new IslandWindow(Settings.Load()) { MediaOptions = new IslandExtrasOptions(), Opacity = 0, IsHitTestVisible = false };
            island.Show();
            Wait(0.5);
            Check("both go on while there is no island, and the next one has them",
                focus.IsBlockRunning && !engine.Book.Timers[0].IsHeld && island.PillTimer.Text.StartsWith("24:", StringComparison.Ordinal), island.PillTimer.Text);

            island.Close();
            engine.Remove(engine.Book.Timers[0].Id);
            focus.Stop();
            module.Stop();

            double Left(FrameworkElement what) => what.TranslatePoint(default, island).X;
            double Right(FrameworkElement what) => what.TranslatePoint(new Point(what.ActualWidth, 0), island).X;
        }

        static string Spoken(Button button) => AutomationProperties.GetName(button);
    }

    /// <summary>What an island costs by itself, with a timer to show, and with a focus block to show.</summary>
    private static void IslandCost()
    {
        SeeThrough();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadTheme(app, light: false);
        var focus = new PomodoroModule { SuppliedOptions = new PomodoroOptions { SilenceNotifications = false } };
        focus.Start();
        var module = new TimersModule { Bell = new Silent(), ShowsNotice = false };
        module.Start();
        var island = new IslandWindow(Settings.Load()) { MediaOptions = new IslandExtrasOptions(), Opacity = 0, IsHitTestVisible = false };
        island.Show();
        Wait(8);

        // Twice round, because the first of anything costs more.
        for (var round = 1; round <= 2; round++)
        {
            Say("the island by itself");
            focus.Toggle();
            Wait(2);
            Say("a focus block on it");
            focus.Stop();
            focus.Start();
            module.Engine!.StartTimer(TimeSpan.FromMinutes(25), "Tea");
            Wait(2);
            Say("a timer on it");
            for (var n = 0; n < 20; n++) module.Engine.StartTimer(TimeSpan.FromMinutes(30), $"{n}");
            Say("21 timers on it");
            foreach (var timer in module.Engine.Book.Timers.ToArray()) module.Engine.Remove(timer.Id);
        }

        focus.Stop();
        module.Stop();
        island.Close();

        static void Say(string what)
        {
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            var before = me.TotalProcessorTime;
            Wait(10);
            me.Refresh();
            Console.WriteLine($"  {what,-22} {(me.TotalProcessorTime - before).TotalMilliseconds,5:0} ms of processor time in 10 s, {me.PrivateMemorySize64 / 1048576.0:0.0} MB private");
        }
    }

    /// <summary>As a screen reader does it.</summary>
    private static void Press(Button button)
    {
        ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(button).GetPattern(PatternInterface.Invoke)).Invoke();
        Wait(0.15);
    }

    private static void Draw(IslandWindow island, string folder, string name)
    {
        const int scale = 2;
        var shell = (FrameworkElement)island.Content;
        var size = new Rect(0, 0, Math.Ceiling(shell.ActualWidth), Math.Ceiling(shell.ActualHeight));
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            var behind = name.StartsWith("light", StringComparison.Ordinal) ? Color.FromRgb(0xD8, 0xDC, 0xE4) : Color.FromRgb(0x1E, 0x24, 0x2C);
            context.DrawRectangle(new SolidColorBrush(behind), null, size);
            context.DrawRectangle(new VisualBrush(shell) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, size);
        }

        var bitmap = new RenderTargetBitmap((int)size.Width * scale, (int)size.Height * scale, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var to = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(to);
    }
}
