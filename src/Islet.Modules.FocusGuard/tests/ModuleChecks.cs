// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Islet.Core;
using Islet.Modules.DynamicIsland;
using Islet.Modules.Usage;

namespace Islet.Modules.FocusGuard.Tests;

internal static partial class Checks
{
    private sealed class PretendSource : IFocusSource
    {
        public Focus Now { get; private set; }

        public TimeSpan Left { get; private set; }

        public event Action? Changed;

        internal bool IsGone { get; private set; }

        internal void Say(Focus focus, double minutes)
        {
            (Now, Left) = (focus, Minutes(minutes));
            Changed?.Invoke();
        }

        public void Dispose() => IsGone = true;
    }

    private sealed class PretendView : IGuardView
    {
        internal List<string> Said { get; } = [];

        internal bool IsClosed { get; private set; }

        public void Say(Saying saying) => Said.Add($"{saying.What} {saying.About.Name}");

        public void Dispose() => IsClosed = true;
    }

    private static void OptionsChecks()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FocusGuardOptions.FilePath)!);
        File.Delete(FocusGuardOptions.FilePath);
        var fresh = FocusGuardOptions.Load();
        Check("nothing is chosen to begin with, and it asks rather than acts", fresh is { Programs.Count: 0, Strict: false, Minutes: 25 });
        var made = fresh.With(Game).With(Chat) with { Strict = true, Minutes = 45 };
        Check("in order of their names", made.Programs.SequenceEqual([Chat, Game]));
        Check("not twice", ReferenceEquals(made.With(Chat), made));
        Check("not Windows, and not Islet", ReferenceEquals(made.With(new ProgramId("explorer.exe", "Explorer")), made) && ReferenceEquals(made.With(Islet), made));
        made.Save();
        var read = FocusGuardOptions.Load();
        Check("saved and read again", read.Programs.SequenceEqual(made.Programs) && read is { Strict: true, Minutes: 45 });

        File.WriteAllText(FocusGuardOptions.FilePath, "{ \"Programs\": [ { \"Key\": \"chat");
        Check("a damaged file: the usual, and nothing is chosen", FocusGuardOptions.Load().Programs.Count == 0);
        Check("  and it is kept aside", File.ReadAllText(FocusGuardOptions.FilePath + ".unreadable").Contains("chat", StringComparison.Ordinal));

        foreach (var (what, text, expected) in new[]
                 {
                     ("written by hand", """{"Programs":[{"Key":"C:\\Program Files\\Chat\\CHAT.EXE","Name":""},{"Key":"chat.exe","Name":"Again"},{"Key":"","Name":"x"},{"Key":"notes.txt","Name":"x"},{"Key":"EXPLORER.EXE","Name":"x"}]}""", "chat.exe=Chat"),
                     ("null where the list is", """{"Programs":null,"Minutes":-5}""", ""),
                     ("null", "null", ""),
                 })
        {
            var parsed = FocusGuardOptions.Parse(text);
            var saw = string.Join(",", parsed.Programs.Select(static p => $"{p.Key}={p.Name}"));
            Check($"{what}: “{expected}”", saw == expected && parsed.Minutes is >= FocusGuardOptions.Shortest and <= FocusGuardOptions.Longest, saw);
        }

        var many = new FocusGuardOptions();
        for (var i = 0; i < 100; i++) many = many.With(new ProgramId($"p{i}.exe", $"P{i}"));
        Check("no more than 60", many.Programs.Count == FocusGuardOptions.MostPrograms);
        File.Delete(FocusGuardOptions.FilePath);
        File.Delete(FocusGuardOptions.FilePath + ".unreadable");
    }

    private static (FocusGuardModule Module, PretendWorld World, PretendSource Source, List<PretendView> Views, List<int> Over) Whole()
    {
        var world = new PretendWorld();
        var source = new PretendSource();
        var views = new List<PretendView>();
        var over = new List<int>();
        var module = new FocusGuardModule
        {
            OpenWorld = () =>
            {
                world.IsOpen = true;
                world.Opened++;
                return world;
            },
            OpenSource = () => source,
            OpenView = _ =>
            {
                views.Add(new PretendView());
                return views[^1];
            },
            SayOver = () => over.Add(1),
            OpenPrograms = () => [Chat, Editor],
        };
        module.Change(Both());
        return (module, world, source, views, over);
    }

    private static void ModuleChecks()
    {
        var (module, world, source, views, over) = Whole();
        Check("off to begin with", !module.EnabledByDefault && module.Engine is null);
        Check("and off, it offers nothing", !module.Commands().Any() && module.Answer("focus 45") is null && module.StartBlock() is null);
        module.Start();
        module.Start();
        Check("on, and no block: nothing listens", world.Opened == 0);
        source.Say(Focus.Running, 25);
        world.To(Chat);
        Check("a notice comes", views is [{ IsClosed: false, Said: ["Offer Chat"] }], $"{views.Count}");
        world.To(Game);
        Check("the same one goes on to the next program", views is [{ IsClosed: false, Said: ["Offer Chat", "Offer Game"] }]);
        world.To(Editor);
        Check("and is closed", views is [{ IsClosed: true }]);
        world.To(Chat);
        module.Stop();
        Check("switched off in the middle: no notice, nothing listens, and it has let go of the Pomodoro", views[^1].IsClosed && !world.IsOpen && source.IsGone && module.Engine is null);
        module.Dispose();

        (module, world, source, _, over) = Whole();
        module.Start();
        module.StartBlock(1);
        world.To(Editor);
        world.Pass(Minutes(2));
        Check("a block that has run its time is said to be over, once", over.Count == 1);
        module.Change(new FocusGuardOptions());
        Check("a block with nothing chosen says so", module.StartBlock() is { Length: > 0 });
        module.Dispose();

        // The real way a Pomodoro is heard of.
        foreach (var (state, expected) in new[]
                 {
                     (IslandTimerState.Idle, Focus.None),
                     (new IslandTimerState(IslandTimerPhase.Focus, Minutes(5), Minutes(25), false, 0), Focus.Running),
                     (new IslandTimerState(IslandTimerPhase.Focus, Minutes(5), Minutes(25), true, 0), Focus.Held),
                     (new IslandTimerState(IslandTimerPhase.ShortBreak, Minutes(5), Minutes(5), false, 1), Focus.None),
                     (new IslandTimerState(IslandTimerPhase.LongBreak, Minutes(5), Minutes(5), true, 1), Focus.None),
                     (new IslandTimerState(IslandTimerPhase.Countdown, Minutes(5), Minutes(5), false, 1), Focus.Hidden),
                 })
        {
            Check($"{state.Phase}{(state.IsPaused ? ", paused" : "")} is {expected}", IslandFocus.Read(state) == expected);
        }

        var seat = new IslandTimerSeat(static _ => { });
        using (var island = new IslandFocus())
        {
            var told = 0;
            island.Changed += () => told++;
            seat.Publish(new IslandTimerState(IslandTimerPhase.Focus, Minutes(20), Minutes(25), false, 0));
            Check("a block on the island is heard", told == 1 && island is { Now: Focus.Running } && island.Left == Minutes(20));
            seat.Clear();
            Check("and its end", told == 2 && island.Now == Focus.None);
        }
    }

    private static void CommandChecks()
    {
        foreach (var (typed, expected) in new (string, int?)[]
                 {
                     ("focus 45", 45), ("focus 45 min", 45), ("Focus for 45 minutes", 45), ("focus 1h", 60), ("focus 2 hours", 120), (" focus 5m ", 5), ("FOCUS 1H", 60),
                     ("focus", null), ("focus 0", null), ("focus 9999", null), ("focus 10h", null), ("focus 45 apples", null), ("focused 45", null), ("focus on 3 things", null), ("focus -5", null), ("focus 4 5", null), ("", null),
                 })
        {
            Check($"“{typed}”: {(expected is null ? "not for this" : $"{expected}")}", FocusGuardModule.Minutes(typed) == expected);
        }

        var (module, world, source, _, _) = Whole();
        module.Start();
        string Ids() => string.Join(" ", module.Commands().Select(static c => c.Id));
        string Title() => module.Commands().Single(static c => c.Id == "focus-guard.toggle").Title;
        Check("no block", Ids() == "focus-guard.toggle focus-guard.show" && Title() == "Guard my focus", Title());
        Run("focus-guard.toggle");
        Check("on", module.Engine!.IsOwn && Title() == "Stop guarding this focus block");
        world.To(Chat);
        Check("a notice is up", Ids() == "focus-guard.back focus-guard.later focus-guard.allow focus-guard.toggle focus-guard.show", Ids());
        Check("and the list does not say about which program", module.Commands().All(static c => !(c.Title + c.Subtitle).Contains("Chat", StringComparison.Ordinal)));
        world.To(Islet);
        Run("focus-guard.back");
        Did("back to work, from the palette", world, "put away chat.exe");
        Run("focus-guard.toggle");
        Check("off", !module.Engine.CanStop);
        Check("a typed one says for how long", module.Answer("focus 45") is { Title: "Guard my focus for 45 minutes" });
        module.Answer("focus 45")!.Run(default);
        Check("typed", module.Engine.Left == Minutes(45));
        module.Engine.Stop();
        string? opened = null;
        module.Commands().Single(static c => c.Id == "focus-guard.show").Run(new ModuleCommandContext(0, page => opened = page));
        Check("the page opens", opened == "Focus guard");

        var ours = module.Shortcuts.Select(static s => s.Id).ToList();
        var bound = ShortcutRegistry.Shared.Bindings.Where(b => ours.Contains(b.Action.Id)).ToList();
        Check("four shortcuts, and none has a key to begin with", bound.Count == 4 && bound.TrueForAll(static b => b.Current.IsEmpty));
        module.Stop();
        Check("gone when it is off", !ShortcutRegistry.Shared.Bindings.Any(b => ours.Contains(b.Action.Id)));

        void Run(string id) => module.Commands().Single(c => c.Id == id).Run(default);
    }

    private static IEnumerable<DependencyObject> Below(DependencyObject from)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var deeper in Below(child)) yield return deeper;
        }
    }

    private static void PageChecks()
    {
        var (module, world, source, _, _) = Whole();
        module.Change(new FocusGuardOptions());
        var page = (FocusGuardSettingsView)module.CreateSettingsView();
        string Words() => string.Join("\n", Below(page).OfType<TextBlock>().Select(static t => t.Text));
        Button Press(string label)
        {
            var button = Below(page).OfType<Button>().First(b => b.Content as string == label);
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            return button;
        }

        Check("off, the page says so, and what it cannot do", Words().Contains("Switch the module on", StringComparison.Ordinal) && Words().Contains("Single websites cannot be blocked", StringComparison.Ordinal));
        module.Start();
        page = (FocusGuardSettingsView)module.CreateSettingsView();
        page.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Check("nothing is chosen, and it says that then nothing happens", Words().Contains("None yet", StringComparison.Ordinal));

        Press("Add one that is open");
        Check("what is open can be chosen", Below(page).OfType<Button>().Count(static b => b.Content as string == "Add") == 2);
        Press("Add");
        Check("one is", module.Options.Programs.SequenceEqual([Chat]) && Below(page).OfType<Button>().Count(static b => b.Content as string == "Add") == 1);
        page.AddFile(@"C:\Windows\explorer.exe");
        page.AddFile(@"C:\Users\somebody\notes.txt");
        page.AddFile(@"C:\Windows\System32\Taskmgr.exe");
        Check("a part of Windows cannot be", module.Options.Programs.SequenceEqual([Chat]) && Words().Contains("never put away", StringComparison.Ordinal));
        page.AddFile(@"C:\Nowhere\Game.exe");
        Check("a file can be, and only its name is kept", module.Options.Has("game.exe") && !File.ReadAllText(FocusGuardOptions.FilePath).Contains("Nowhere", StringComparison.Ordinal));

        Press("Start a block");
        Check("a block starts, and the page has Stop", module.Engine!.IsOwn && Words().Contains("A block is on until", StringComparison.Ordinal));
        world.To(Chat);
        world.Hold = Hold.Call;
        world.Pass(Seconds(4));
        Check("it says why one is left alone", Words().Contains("because you are on a call", StringComparison.Ordinal));
        world.To(Editor);
        Check("and no longer once something else is in front", !Words().Contains("because you are on a call", StringComparison.Ordinal));
        Press("Stop the block");
        Check("and Stop stops it", !module.Engine.CanStop && Words().Contains("No focus block is on", StringComparison.Ordinal));
        source.Say(Focus.Running, 25);
        Press("Stop for this block");
        Check("the same in a Pomodoro", module.Engine.IsStoodDown && Words().Contains("It starts again with the next one", StringComparison.Ordinal));

        Below(page).OfType<CheckBox>().Single().IsChecked = true;
        Check("strict is a choice", module.Options.Strict && FocusGuardOptions.Load().Strict);
        Press("Remove");
        Check("one can be taken off", !module.Options.Has("chat.exe"));

        Press("Add one that is open");
        foreach (var control in Below(page).Where(static c => c is ButtonBase or ComboBox))
        {
            var name = AutomationProperties.GetName(control);
            if (name.Length == 0 && (control as ContentControl)?.Content is not string) Check($"a {control.GetType().Name} has a name", false);
        }

        Check("every control on the page has a name", true);
        foreach (var what in Enum.GetValues<Said>())
        {
            var notice = new GuardNotice(module);
            var title = notice.Fill(new Saying(what, Chat, 1));
            var buttons = Below(notice).OfType<Button>().ToList();
            Check($"{what}: the title is read out with what is under it, and the block can be stopped",
                AutomationProperties.GetName(title).Contains("Chat", StringComparison.Ordinal) && buttons.Exists(static b => b.Content as string == "Stop the block") &&
                buttons.Exists(static b => b.Content as string == "Back to work") == (what == Said.Offer), AutomationProperties.GetName(title));
            notice.Close();
        }

        module.Dispose();
    }
}
