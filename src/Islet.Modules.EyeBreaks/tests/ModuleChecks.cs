// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.EyeBreaks.Tests;

internal static partial class Checks
{
    private static void WindowsChecks()
    {
        const uint maximised = 0x01000000, caption = 0x00C00000;

        // The same screen at four scales, and one to the left of the first.
        foreach (var screen in new ScreenRect[] { new(0, 0, 1920, 1080), new(0, 0, 2400, 1350), new(0, 0, 2880, 1620), new(-3840, -200, 0, 1960) })
        {
            Check($"a window over all of {screen.Width} × {screen.Height} is full screen", WindowsWorld.IsFullScreen(screen, screen, 0, "Player"));
            Check("  one that leaves the taskbar is not",
                !WindowsWorld.IsFullScreen(new ScreenRect(screen.Left, screen.Top, screen.Right, screen.Bottom - 60), screen, 0, "Player"));
            var beyond = new ScreenRect(screen.Left - 8, screen.Top - 8, screen.Right + 8, screen.Bottom + 8);
            Check("  nor a maximised one, though it reaches over every edge", !WindowsWorld.IsFullScreen(beyond, screen, maximised | caption, "Editor"));
            Check("  nor the desktop or Task View", !WindowsWorld.IsFullScreen(screen, screen, 0, "WorkerW") && !WindowsWorld.IsFullScreen(screen, screen, 0, "XamlExplorerHostIslandWindow"));
        }

        // Windows calls every window that covers a screen a full-screen program.
        var glass = new WholeScreen.Cover(0x14000000, 0x08280028, "Chrome_WidgetWin_1");
        var film = new WholeScreen.Cover(0x94000000, 0x00000008, "Player");
        var desktop = new WholeScreen.Cover(0x96000000, 0x00200080, "Progman");
        var editor = new WholeScreen.Cover(0x14CF0000 | maximised, 0x00000100, "Editor");
        Check("a sheet that clicks go through is not a full-screen program", WholeScreen.IsOnlyGlass([glass, desktop]));
        Check("  nor with a maximised window under it", WholeScreen.IsOnlyGlass([glass, editor, desktop]));
        Check("  but a film under it is one", !WholeScreen.IsOnlyGlass([glass, film, desktop]) && !WholeScreen.IsOnlyGlass([film, glass]));
        Check("a film alone is one", !WholeScreen.IsOnlyGlass([film, desktop]));
        Check("and with nothing to explain it Windows is believed", !WholeScreen.IsOnlyGlass([desktop]) && !WholeScreen.IsOnlyGlass([]));
        Check("the windows here can be asked about", WholeScreen.Covers() is not null && WholeScreen.State() is >= 0 and <= 7);

        Check("a screen held on is a film", WindowsWorld.ScreenIsHeldOn(held: true, byIslet: false));
        Check("but not when Islet's own Keep awake holds it", !WindowsWorld.ScreenIsHeldOn(held: true, byIslet: true) && !WindowsWorld.ScreenIsHeldOn(held: false, byIslet: false));

        var now = new DateTime(2026, 12, 25, 15, 0, 0, DateTimeKind.Utc);
        var began = now.AddMinutes(-40).ToFileTimeUtc();
        Check("a program that began to listen and has not stopped is in a call", WindowsWorld.IsListening(began, 0, now));
        Check("one that has stopped is not", !WindowsWorld.IsListening(began, now.AddMinutes(-1).ToFileTimeUtc(), now));
        Check("one that never listened is not", !WindowsWorld.IsListening(0, 0, now));
        Check("one that crashed yesterday does not keep breaks away for ever", !WindowsWorld.IsListening(now.AddDays(-1).ToFileTimeUtc(), 0, now));

        var real = new WindowsWorld();
        Check("the real Windows answers", real.Clock > TimeSpan.Zero && real.Idle >= TimeSpan.Zero && Enum.IsDefined(real.Busy(quietToo: true)));

        ScreenInfo[] two = [Screen(new(0, 0, 1920, 1080), 1.25), Screen(new(1920, -300, 5760, 1860), 2)];
        Check("the dimming covers every screen, wherever it is", SoftSheet.Everything(two) == new ScreenRect(0, -300, 5760, 1860));
        Check("and with none there is nothing to cover", SoftSheet.Everything([]) == default);
        Check("one can still read through it", SoftSheet.Darkest <= 0.5);
    }

    private static ScreenInfo Screen(ScreenRect area, double scale) => new()
    {
        Id = $"{area}", DeviceName = "pretend", Number = 1, IsPrimary = area.Left == 0, Scale = scale, Bounds = area, WorkArea = area, Handle = default,
    };

    private static void OptionChecks()
    {
        File.Delete(EyeBreakOptions.FilePath);
        Check("it is off until somebody switches it on", !new EyeBreaksModule().EnabledByDefault);
        Check("the file is where the others are", EyeBreakOptions.FilePath == Path.Combine(Log.Directory, "eye-breaks.json"));
        Check("without a file: 20 seconds every 20 minutes, a small notice, and no longer break",
            EyeBreakOptions.Load() is { EveryMinutes: 20, Seconds: 20, LongBreaks: false, Way: Way.Notice });
        var chosen = new EyeBreakOptions { EveryMinutes = 30, Seconds = 60, LongBreaks = true, LongEveryMinutes = 90, LongMinutes = 10, Way = Way.Dim };
        chosen.Save();
        Check("what is chosen is there the next time", EyeBreakOptions.Load() == chosen);
        File.WriteAllText(EyeBreakOptions.FilePath, "{ not json");
        Check("a damaged file is no trouble", EyeBreakOptions.Load() == new EyeBreakOptions());
        var silly = EyeBreakOptions.Parse("""{ "EveryMinutes": 0, "Seconds": 90000, "LongEveryMinutes": -4, "LongMinutes": 9999, "Way": 7 }""");
        Check("nothing in it can make a break that never ends, or never stops coming",
            silly is { EveryMinutes: 5, Seconds: 120, LongEveryMinutes: 20, LongMinutes: 30, Way: Way.Notice }, silly.ToString());
        Check("not even null", EyeBreakOptions.Parse("null") == new EyeBreakOptions());
        File.Delete(EyeBreakOptions.FilePath);
    }

    private sealed class PretendView(List<string> did, bool isLong) : IBreakView
    {
        internal TimeSpan Left { get; private set; }

        internal bool IsLong => isLong;

        public void Say(TimeSpan left) => Left = left;

        public void Dispose() => did.Add("closed");
    }

    private static (PretendWorld World, EyeBreaksModule Module, List<string> Did) Module()
    {
        var world = new PretendWorld();
        List<string> did = [];
        return (world, new EyeBreaksModule
        {
            OpenWorld = () => world,
            OpenView = (_, isLong) =>
            {
                did.Add("shown");
                return new PretendView(did, isLong);
            },
        }, did);
    }

    private static void ModuleChecks()
    {
        var (world, module, did) = Module();
        using var _ = module;
        Check("switched off, there is no timer and nothing counts", module.TimerInterval is null && module.Engine is null);
        module.Start();
        module.Start();
        Check("switched on, there is one slow timer", module.TimerInterval == TimeSpan.FromSeconds(15));
        var engine = module.Engine!;
        engine.ToBreak(world);
        Check("a break is shown once, and its seconds are counted", string.Join(' ', did) == "shown" && module.TimerInterval == TimeSpan.FromSeconds(1));
        engine.Go(world, 0.4);
        Check("and closed when it is over, with the slow timer again", string.Join(' ', did) == "shown closed" && module.TimerInterval == TimeSpan.FromSeconds(15));

        engine.ToBreak(world);
        world.Hold = Hold.FullScreen;
        engine.Go(world, 3 / 60.0);
        Check("a film that begins closes it", did.Count == 4 && engine.Phase == Phase.Waiting);
        engine.Pause();
        Check("paused, there is no timer at all", module.TimerInterval is null);
        engine.Resume();
        Check("and carrying on brings it back", module.TimerInterval == TimeSpan.FromSeconds(15));
        world.Hold = Hold.None;
        engine.ToBreak(world);
        module.Stop();
        Check("switched off during a break, the screen is free at once", did[^1] == "closed" && did.Count == 6 && module.TimerInterval is null && module.Engine is null);
        module.Stop();

        // The real timer, once.
        module.Start();
        module.Engine!.Now();
        world.Clock += TimeSpan.FromSeconds(21);
        var frame = new DispatcherFrame();
        var limit = new DispatcherTimer(TimeSpan.FromSeconds(4), DispatcherPriority.Normal, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        module.Engine.Changed += () => frame.Continue = false;
        Dispatcher.PushFrame(frame);
        limit.Stop();
        Check("the timer does tick by itself", module.Engine.Phase == Phase.Counting && did[^1] == "closed");
        module.Stop();
    }

    private static void CommandChecks()
    {
        var (world, module, _) = Module();
        using var __ = module;
        Check("nothing is offered while it is off", !module.Commands().Any());
        module.Start();
        string Ids() => string.Join(' ', module.Commands().Select(c => c.Id));
        void Do(string id) => module.Commands().Single(c => c.Id == id).Run(default);

        Check("while counting: one now, or pause", Ids() == "eye-breaks.now eye-breaks.pause", Ids());
        Do("eye-breaks.now");
        Check("during a break: skip, or in five minutes", module.Engine!.Phase == Phase.Break && Ids() == "eye-breaks.skip eye-breaks.later eye-breaks.pause", Ids());
        Do("eye-breaks.later");
        Check("in five minutes does that", module.Engine.Phase == Phase.Later && Ids() == "eye-breaks.skip eye-breaks.now eye-breaks.pause", Ids());
        Do("eye-breaks.skip");
        Check("skip does that", module.Engine.Phase == Phase.Counting);
        var pause = module.Commands().Single(c => c.Id == "eye-breaks.pause").Title;
        Do("eye-breaks.pause");
        var carryOn = module.Commands().Single(c => c.Id == "eye-breaks.pause").Title;
        Check($"“{pause}”, then “{carryOn}”", module.Engine.Phase == Phase.Paused && pause != carryOn);
        Do("eye-breaks.pause");
        Check("and it counts again", module.Engine.Phase == Phase.Counting);

        Check("no shortcut has a key until somebody chooses one",
            ShortcutRegistry.Shared.Bindings.Where(b => b.Action.Id.StartsWith("eye-breaks.", StringComparison.Ordinal)).ToList() is { Count: 3 } mine && mine.All(b => b.Action.Default.IsEmpty));
        module.Stop();
        Check("and they are gone when it is off", !ShortcutRegistry.Shared.Bindings.Any(b => b.Action.Id.StartsWith("eye-breaks.", StringComparison.Ordinal)));
    }

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T found) yield return found;
            foreach (var deeper in All<T>(child)) yield return deeper;
        }
    }

    private static string TextOf(DependencyObject root) => string.Join('\n', All<TextBlock>(root).Select(t => t.Text).Concat(All<ContentControl>(root).Select(c => c.Content as string)));

    private static void PageChecks()
    {
        File.Delete(EyeBreakOptions.FilePath);
        var (world, module, _) = Module();
        using var __ = module;
        var off = (EyeBreaksSettingsView)module.CreateSettingsView();
        Check("with the module off the page says to switch it on", TextOf(off).Contains("Switch the module on", StringComparison.Ordinal));
        module.Start();
        var page = (EyeBreaksSettingsView)module.CreateSettingsView();
        Check("looking at the page changes nothing", !File.Exists(EyeBreakOptions.FilePath));
        var named = All<Control>(page).Where(c => c is ButtonBase or ComboBox).ToList();
        Check("everything on it has a name for a screen reader", named.Count >= 8 && named.All(c => AutomationProperties.GetName(c).Length > 0),
            string.Join(", ", named.Select(AutomationProperties.GetName)));

        var text = TextOf(page);
        Check("it says when the next one comes", text.Contains("after about 20 more minutes", StringComparison.Ordinal));
        Check("it says what a break waits for", text.Contains("microphone", StringComparison.Ordinal) && text.Contains("Pomodoro", StringComparison.Ordinal));
        string[] claims = ["health", "strain", "tired", "protect", "prevent", "doctor", "medical", "relie", "20-20-20", "good for", "eyesight", "vision"];
        var said = claims.Where(c => (text + module.Description).Contains(c, StringComparison.OrdinalIgnoreCase)).ToList();
        Check("and claims nothing about health", said.Count == 0, string.Join(", ", said));

        ComboBox Choice(string start) => All<ComboBox>(page).Single(c => AutomationProperties.GetName(c).StartsWith(start, StringComparison.Ordinal));
        Choice("How much use until a break").SelectedIndex = 0;
        Check("a choice is saved and in force at once", EyeBreakOptions.Load().EveryMinutes == 10 && module.Engine!.Options.EveryMinutes == 10);
        All<CheckBox>(page).Single().IsChecked = true;
        Check("and so is the tick, however it was made", EyeBreakOptions.Load().LongBreaks && Choice("How long a longer").IsEnabled);
        Choice("What a break looks like").SelectedIndex = 1;
        Check("and how it looks", EyeBreakOptions.Load().Way == Way.Dim);

        module.Change(module.Options with { EveryMinutes = 17 });
        var again = (EyeBreaksSettingsView)module.CreateSettingsView();
        Check("a time from a file somebody wrote is in the list, and stays", EyeBreakOptions.Load().EveryMinutes == 17 &&
            All<ComboBox>(again).First().SelectedItem is not null);

        // The longest, said on the page for each state.
        world.Hold = Hold.FullScreen;
        module.Engine!.Go(world, 30);
        Check("the reason for waiting is said", Wording.Now(module.Engine).Contains("whole screen", StringComparison.Ordinal));
        File.Delete(EyeBreakOptions.FilePath);
    }

    private static void NoticeChecks()
    {
        List<string> did = [];
        foreach (var isLong in new[] { false, true })
        {
            did.Clear();
            var inside = BreakNotice.Inside(isLong, Look.Text(""), () => did.Add("skip"), () => did.Add("later"));
            var buttons = All<Button>(inside).ToList();
            Check($"the {(isLong ? "longer" : "short")} notice has Skip and In five minutes", string.Join('|', buttons.Select(b => b.Content)) == "Skip|In five minutes");
            foreach (var button in buttons) button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("  which do that", string.Join(' ', did) == "skip later");
            Check("  with a name for a screen reader", buttons.All(b => AutomationProperties.GetName(b).Length > 10) && AutomationProperties.GetName((TextBlock)inside.Children[0]).Contains('.'));
        }

        Check("the seconds are counted down", Wording.Left(TimeSpan.FromSeconds(19.2)) == "20 seconds left" && Wording.Left(TimeSpan.FromSeconds(0.4)) == "1 second left");
        Check("and the minutes", Wording.Left(TimeSpan.FromSeconds(299.5)) == "5:00 left" && Wording.Left(TimeSpan.FromSeconds(91)) == "1:31 left", Wording.Left(TimeSpan.FromSeconds(91)));

        // Two notices at once, on a pretend screen at each scale: never on top of one another, never off it.
        foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 })
        {
            var screen = new ScreenRect(-(int)(1920 * scale), 0, 0, (int)(1040 * scale));
            var (first, second) = (new CornerPlace(() => { }), new CornerPlace(() => { }));
            var (width, height, gap) = ((int)(340 * scale), (int)(170 * scale), (int)(16 * scale));
            var a = first.Take(screen, width, height, gap);
            var b = second.Take(screen, width, height, gap);
            Check($"beside another notice there is room at {scale * 100:0} %", b.Y + height <= a.Y && a.X + width < screen.Right && b.Y >= screen.Top);
            first.Leave();
            second.Leave();
        }
    }
}
