// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Shapes;
using Islet.Core;
using static Islet.App.Tests.Program;

namespace Islet.App.Tests;

internal static class HomeChecks
{
    internal static void Run()
    {
        Theme.Options.Favourites = [];
        Theme.Options.OpenGroups = [];

        // ---- the first frame, with nothing running
        var settings = new Settings();
        var home = new HomePage(settings, Host([]));
        home.Measure(new Size(800, 600));
        home.Arrange(new Rect(0, 0, 800, 600));
        home.UpdateLayout();
        Check(Text(home, "CpuValue").Text.EndsWith('%') && Text(home, "CpuSpan").Text.Contains("on average since Windows started", StringComparison.Ordinal), "in the first frame the processor has a true figure, and says which: " + Text(home, "CpuSpan").Text);
        Check(((RowDefinition)home.FindName("BelowAverage")).ActualHeight > 0, "and the graph has something in it");
        Check(((ColumnDefinition)home.FindName("MemUsedColumn")).ActualWidth > 0 && ((ColumnDefinition)home.FindName("DiskUsedColumn")).ActualWidth > 0, "memory and storage are drawn");
        Check(Text(home, "NothingRunning").Visibility == Visibility.Visible && Text(home, "NothingPinned").Visibility == Visibility.Visible, "with nothing running and nothing pinned, it says so");
        home.Dispose();

        // ---- in the window, with things going on
        var left = "24:59 left";
        var focus = true;
        var stopped = 0;
        var recording = true;
        var host = Host([
            new PretendOffering("pomodoro", "Focus timer", () => focus ? Focus(() => left, () => stopped++).Commands() : [Command("pomodoro.toggle", "Start a focus block", "", () => focus = true)]),
            new PretendOffering("capture", "Capture", () => recording ? Recorder(() => recording = false).Commands() : []),
        ]);
        foreach (var module in host.Modules.OfType<PretendOffering>()) host.Start(module);

        Theme.Options.Favourites = ["pomodoro"];
        var window = Stage.Show(new MainWindow(settings, host));
        Application.Current.MainWindow = window;
        window.Width = 1080;
        window.Height = 720;
        Stage.Wait(300);
        home = (HomePage)((ContentPresenter)window.FindName("PageHost")).Content;

        Check(Says("Recording the screen") && Says("Focus timer") && Says("24:59 left"), "a recording and a timer are on Home");
        Check(Seen("RunningCard") && Seen("PinnedCard") && Seen("ProcessorCard"), "with what is pinned, without scrolling");
        var scroller = (ScrollViewer)home.FindName("Scroller");
        Check(scroller.ScrollableHeight <= 1, $"the whole of Home fits in the window as it opens ({scroller.ScrollableHeight:0} over)");
        // This computer may have every reading, and then the card for one that has none, or only
        // some, is never seen. And a screen 1024 wide does not have room for the width the window asks for.
        string[] names = ["Processor", "SAMSUNG MZVL8512HELU", "Battery", "Graphics"];
        TemperatureReading[] warm = [.. names.Select((name, i) => new TemperatureReading(name, 61 - i, false, ""))];
        foreach (var (wide, readings) in new[] { (1080, 0), (1080, 1), (1080, 4), (1024, 0), (1024, 1), (1024, 4) })
        {
            window.Width = wide;
            Stage.Settle();
            home.ShowHeat(new HomePage.HeatSample(warm[..readings], null, null), fansCanBeTrusted: true);
            home.UpdateLayout();
            Check(((Button)home.FindName("EnableFansButton")).IsVisible && scroller.ScrollableHeight <= 1, $"{wide} wide, so does Home on a PC with {readings} temperatures and no fan speeds yet ({scroller.ExtentHeight - scroller.ViewportHeight:0} over)");
        }

        window.Width = 1080;
        Stage.Settle();
        Check(Button("Focus timer, open its page") is not null, "what is pinned can be opened from there");

        var before = Button("Stop recording");
        left = "24:58 left";
        Stage.Wait(1300);
        Check(Says("24:58 left") && ReferenceEquals(before, Button("Stop recording")), "the time goes on, and the buttons are not replaced under anybody's finger");

        Button("Stop recording")!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Stage.Settle();
        Check(!recording && !Says("Recording the screen") && Says("24:58 left"), "its button stops the recording, and the row goes");

        focus = false;
        Stage.Wait(1200);
        Check(Text(home, "NothingRunning").IsVisible && Button("Start a focus block") is not null, "with nothing going on it offers something to start");
        Button("Start a focus block")!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Stage.Settle();
        Check(focus && Says("Focus timer") && Says("24:58 left"), "and starts it");

        KeepAwake.On(keepScreenOn: false, TimeSpan.FromMinutes(1));
        Stage.Wait(1200);
        Check(Says("Keeping this computer awake"), "keeping awake is shown");
        Button("Let this computer sleep again")!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(!KeepAwake.IsOn, "and can be ended there");

        var unnamed = SidebarChecks.Unnamed(home);
        Check(unnamed.Count == 0, "everything on it that can be pressed has a name" + (unnamed.Count == 0 ? "" : ": " + string.Join(", ", unnamed)));
        Check(stopped == 0, "nothing was stopped that nobody pressed");

        foreach (var (w, h) in ((double, double)[])[(window.MinWidth, window.MinHeight), (960, 540)])
        {
            window.Width = w;
            window.Height = h;
            Stage.Settle();
            var right = Stage.Under<Border>(home).Where(b => b.IsVisible && b.Name.EndsWith("Card", StringComparison.Ordinal)).Max(b => b.TranslatePoint(new Point(b.ActualWidth, 0), home).X);
            Check(right <= home.ActualWidth && Seen("RunningCard"), $"at {w} by {h} nothing is cut off, and what is running is on screen");
        }

        window.Hide();

        bool Says(string words) => Stage.Under<TextBlock>(home).Any(t => t.IsVisible && t.Text == words);
        Button? Button(string spoken) => Stage.Under<Button>(home).FirstOrDefault(b => b.IsVisible && AutomationProperties.GetName(b) == spoken);
        bool Seen(string name)
        {
            var card = (FrameworkElement)home.FindName(name);
            return card.IsVisible && card.TranslatePoint(new Point(0, card.ActualHeight), home).Y <= home.ActualHeight;
        }
    }

    private static TextBlock Text(HomePage home, string name) => (TextBlock)home.FindName(name);

    private static ModuleHost Host(IModule[] modules)
    {
        var host = new ModuleHost();
        foreach (var module in modules) host.Register(module);
        return host;
    }

    internal static ModuleCommand Command(string id, string title, string subtitle, Action run, string? confirm = null) => new()
    {
        Id = id, Title = title, Subtitle = subtitle, Confirm = confirm,
        Run = _ =>
        {
            run();
            return null;
        },
    };

    internal static PretendOffering Focus(Func<string> left, Action stop) => new("pomodoro", "Focus timer", () =>
    [
        Command("pomodoro.toggle", "Pause the focus block", left(), () => { }),
        Command("pomodoro.stop", "Stop the focus timer", left(), stop, "Stop the timer?"),
    ]);

    internal static PretendOffering Recorder(Action stop) => new("capture", "Capture", () =>
    [
        Command("capture.record-stop", "Stop recording", "Saves it", stop),
        Command("capture.record-pause", "Pause recording", "", () => { }),
    ]);
}
