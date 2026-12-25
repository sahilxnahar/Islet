// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Timers.Tests;

internal static partial class Checks
{
    private static void FileChecks()
    {
        Console.WriteLine("The files");

        Check("the data folder is a throwaway one", Log.Directory.Contains("islet-checks", StringComparison.Ordinal));
        Check("with no file there is nothing, and nothing is lost", BookFile.Load(out var lost).IsEmpty && !lost);

        var clock = Monday();
        var engine = new TimerEngine(clock, clock, new Book(), BookFile.Save);
        engine.StartTimer(M(5), "Tea");
        var daily = Daily(9);
        engine.Put(daily);
        var read = BookFile.Load(out lost);
        Check("everything comes back", read.Timers.Single().Name == "Tea" && read.Reminders.Single() is { Text: "Tablets", Days.Count: 7 } && !lost);

        File.WriteAllText(BookFile.FilePath, "{ \"Timers\": [ {");
        read = BookFile.Load(out lost);
        Check("a damaged file falls back to the copy before it", read.Timers.Count == 1 && !lost, $"{read.Timers.Count} timers, lost {lost}");
        File.WriteAllText(BookFile.FilePath + ".bak", "nonsense");
        read = BookFile.Load(out lost);
        Check("with both damaged it starts empty, says so, and keeps the damaged one",
            read.IsEmpty && lost && File.Exists(BookFile.FilePath + ".unreadable") && !File.Exists(BookFile.FilePath));

        engine.Remove(daily.Id);
        engine.Remove(engine.Book.Timers[0].Id);
        Check("with nothing left there is no file, and no copy of what it said", !File.Exists(BookFile.FilePath) && !File.Exists(BookFile.FilePath + ".bak"));

        var odd = BookFile.Parse("""{ "Timers": [null, {"Length":"-1.00:00:00"}], "Reminders": [{"Text":null,"Days":[9,1,1]}, null], "Stopwatch": null }""");
        Check("a hand-edited file cannot break it", odd.Timers.Single().Length == Lengths.Shortest && odd.Reminders.Single().Days.Count == 1 && odd.Stopwatch.IsClear);
        var survived = Engine(clock, odd);
        survived.Look();
        Check("and what is left of it works", survived.Due.Count + survived.Book.Reminders.Count > 0);

        engine = new TimerEngine(clock, clock, new Book(), static _ => false);
        engine.StartTimer(M(5));
        Check("a save that fails is known about", engine.SaveFailed && clock.Due is not null);

        var options = new TimersOptions { Sound = SoundChoice.Repeat, SoundWhenQuiet = true, SnoozeMinutes = 15 };
        options.Save();
        Check("the choices come back", TimersOptions.Load() is { Sound: SoundChoice.Repeat, SoundWhenQuiet: true, SnoozeMinutes: 15 });
        Check("and odd ones are put right", TimersOptions.Parse("""{ "SnoozeMinutes": -4 }""").SnoozeMinutes == 1);
        File.Delete(TimersOptions.FilePath);
    }

    private static (TimersModule Module, FakeClock Clock, FakeBell Bell) Module(FakeClock? clock = null)
    {
        clock ??= Monday();
        var bell = new FakeBell();
        return (new TimersModule
        {
            OpenClock = () => clock, OpenAlarm = () => clock, Bell = bell, Soon = static action => action(), ShowsNotice = false,
        }, clock, bell);
    }

    private static void ModuleChecks()
    {
        Console.WriteLine("The module");

        var (module, clock, bell) = Module();
        Check("on for a new install, off it offers nothing", module.EnabledByDefault && !module.Commands().Any());
        Check("and answers nothing", module.Answer("timer 1 min") is null);
        module.Start();
        Check("started with nothing set, it waits for nothing and writes nothing", clock.Due is null && !clock.Listening && !File.Exists(BookFile.FilePath));

        var ids = module.Commands().Select(c => c.Id).ToList();
        Check("a length that is typed gets a timer of that length, and not the ten-minute one", module.Answer("timer 1 min") is { Id: "timers.start-typed", Title: "Start a timer for 1 minute" });
        Check("one that is in the list already is the one in the list", module.Answer("timer 5 min") is { Id: "timers.start-5" } five && five.Title == module.Commands().Single(c => c.Id == "timers.start-5").Title);
        Check("the palette can start each quick timer, the stopwatch, and open the page",
            ids.SequenceEqual(["timers.start-5", "timers.start-10", "timers.start-25", "timers.stopwatch", "timers.show"]), string.Join(' ', ids));
        string? opened = null;
        module.Commands().Single(c => c.Id == "timers.show").Run(new ModuleCommandContext(IntPtr.Zero, page => opened = page));
        Check("the page is opened by its name", opened == module.Name);

        module.Commands().First().Run(default);
        module.Engine!.Put(new Reminder { Text = "SECRET", Time = new TimeOnly(10, 5), Date = new DateOnly(2027, 1, 11) });
        clock.Pass(M(5));
        Check("two things due at once ring once", module.Engine.Due.Count == 2 && bell.Rung is 1 or 2 && bell.Ringing);
        Check("the palette can answer, in words that give nothing away",
            module.Commands().Take(2).Select(c => c.Id).SequenceEqual(["timers.answer", "timers.snooze"]) &&
            module.Commands().All(c => !(c.Title + c.Subtitle + c.Keywords).Contains("SECRET", StringComparison.Ordinal)));
        module.Commands().First(c => c.Id == "timers.snooze").Run(default);
        Check("answering stops the sound", !bell.Ringing && module.Engine.Due.Count == 0);
        clock.Pass(M(5));
        module.Commands().First(c => c.Id == "timers.answer").Run(default);
        Check("and leaves nothing behind", module.Engine.Book.IsEmpty && clock.Due is null);
        Check("what somebody wrote is not in the log", !File.ReadAllText(Log.FilePath).Contains("SECRET", StringComparison.Ordinal));

        var rung = bell.Rung;
        bell.IsQuiet = true;
        module.Engine.StartTimer(M(1));
        clock.Pass(M(1));
        Check("during Do Not Disturb it is due all the same, without the sound", module.Engine.Due.Count == 1 && bell.Rung == rung);
        module.AnswerAll();
        module.Options.SoundWhenQuiet = true;
        module.Engine.StartTimer(M(1));
        clock.Pass(M(1));
        Check("with the sound for whoever asked for it", bell.Rung == rung + 1);
        module.AnswerAll();
        module.Options.Sound = SoundChoice.None;
        module.Engine.StartTimer(M(1));
        clock.Pass(M(1));
        Check("and never when there is to be no sound", bell.Rung == rung + 1);
        module.AnswerAll();

        var shortcuts = ShortcutRegistry.Shared.Bindings.Where(b => b.Action.Id.StartsWith("timers.", StringComparison.Ordinal)).ToList();
        Check("there are shortcuts, and none has a key", shortcuts.Count == 5 && shortcuts.TrueForAll(s => s.Current.IsEmpty));

        module.Engine.StartTimer(H(1));
        module.Stop();
        Check("stopped, it holds nothing", clock.Due is null && !clock.Listening && !ShortcutRegistry.Shared.Bindings.Any(b => b.Action.Id.StartsWith("timers.", StringComparison.Ordinal)));
        clock.Pass(H(2));
        module.Start();
        Check("and started again, it catches up", module.Engine!.Due.Single().Late == H(1));
        module.AnswerAll();
        module.Stop();
    }

    // ---- the page ----

    private static void PageChecks()
    {
        Console.WriteLine("The pages");

        var (module, clock, _) = Module();
        var page = (TimersView)module.CreateWorkspaceView();
        Check("off, the page says so and offers nothing", Texts(page).Any(t => t.StartsWith("This is switched off", StringComparison.Ordinal)) && Controls(page).All(c => !Visible(c)));

        module.Start();
        page = (TimersView)module.CreateWorkspaceView();
        Press("Start a timer for 25 minutes");
        Reopen();
        Check("a quick timer is on the page", Texts(page).Contains("25-minute timer") && Texts(page).Contains("25:00"));

        Field("Length of the timer").Text = "1h 20m";
        Check("the page says how it read the length", Texts(page).Contains("1 hour 20 minutes."));
        Field("Name of the timer").Text = "Roast";
        Press("Start the timer");
        Reopen();
        Check("and starts it with its name", Texts(page).Contains("Roast") && module.Engine!.Book.Timers.Count == 2);
        Field("Length of the timer").Text = "soon";
        Press("Start the timer");
        Check("a length that makes no sense starts nothing", module.Engine!.Book.Timers.Count == 2);

        Press("Pause: Roast");
        Reopen();
        Check("paused, the button carries it on", Names(Controls(page)).Contains("Carry on: Roast") && Texts(page).Contains("Paused"));

        Field("What to be reminded of").Text = "Bins";
        Check("half a reminder is not thrown away with the page", page.IsHoldingWork);
        Field("Time of the reminder").Text = "9:00";
        Check("a time already gone by means tomorrow, and the page says so",
            Texts(page).Any(t => t.StartsWith("Once, tomorrow at 09:00, which is in 23 hours", StringComparison.Ordinal)), string.Join(" | ", Texts(page)));
        Field("Day of the reminder").Text = "today";
        Check("unless today was asked for", Texts(page).Any(t => t.StartsWith("That has already gone by", StringComparison.Ordinal)));
        Toggle(Controls(page).OfType<CheckBox>().Single(c => Names([c])[0] == "Repeat every Thursday"));
        Check("a day ticked by a screen reader makes it repeat", Texts(page).Any(t => t.StartsWith("Thursday, starting Thursday at 09:00", StringComparison.Ordinal)), string.Join(" | ", Texts(page)));
        Check("and a date is then not asked for", !Field("Day of the reminder").IsEnabled);
        Press("Add reminder");
        Check("adding it empties the form", !page.IsHoldingWork && module.Engine.Book.Reminders.Single() is { Text: "Bins", Repeats: true });

        Reopen();
        Press("Change: Bins");
        Check("changing it puts it back in the form", Field("What to be reminded of").Text == "Bins" && page.IsHoldingWork);
        Field("What to be reminded of").Text = "Bins out";
        Press("Save the change to this reminder");
        Check("and saves the same one", module.Engine.Book.Reminders.Single().Text == "Bins out");

        Press("Start: stopwatch");
        clock.Pass(M(1));
        Reopen();
        Press("Mark a lap");
        Reopen();
        Check("laps are listed", Texts(page).Any(t => t.StartsWith("Lap 1:", StringComparison.Ordinal)));

        clock.Pass(M(25));
        Reopen();
        Check("what is due can be answered on the page", Names(Controls(page)).Contains("Stop: 25-minute timer"));

        var shown = Controls(page).Where(Visible).ToList();
        var names = Names(shown);
        Check("every control has a name a screen reader can say", names.TrueForAll(n => n.Trim().Length > 0));
        Check("and no two have the same one", names.Distinct(StringComparer.Ordinal).Count() == names.Count, string.Join(" | ", names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key)));
        Check("every control can be reached with Tab", shown.TrueForAll(c => c is { Focusable: true, IsTabStop: true }));

        var settings = (DependencyObject)module.CreateSettingsView();
        Check("the settings page says what happens during Do Not Disturb", Texts(settings).Any(t => t.Contains("still shown while Do Not Disturb is on", StringComparison.Ordinal)));
        Check("and its controls have names", Names(Controls(settings)).TrueForAll(n => n.Length > 0));
        Toggle(Controls(settings).OfType<CheckBox>().Single());
        Check("a choice pressed by a screen reader is saved", TimersOptions.Load().SoundWhenQuiet);
        Controls(settings).OfType<ComboBox>().First().SelectedIndex = 0;
        Check("and so is one from a list", TimersOptions.Load().Sound == SoundChoice.None && !Controls(settings).OfType<CheckBox>().Single().IsEnabled);
        module.Stop();

        // The page listens only while it is on a screen, so here it is made again instead.
        void Reopen()
        {
            page = (TimersView)module.CreateWorkspaceView();
        }

        void Press(string name)
        {
            ((IInvokeProvider)UIElementAutomationPeer
                .CreatePeerForElement(Controls(page).OfType<Button>().Single(b => Names([b])[0] == name)).GetPattern(PatternInterface.Invoke)).Invoke();

            // A press through UI Automation happens a moment later.
            Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);
        }

        TextBox Field(string starts) => Controls(page).OfType<TextBox>().Single(b => Names([b])[0].StartsWith(starts, StringComparison.Ordinal));

        static void Toggle(CheckBox box) =>
            ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(box).GetPattern(PatternInterface.Toggle)).Toggle();

        static List<string> Names(IEnumerable<Control> controls) =>
            [.. controls.Select(c => UIElementAutomationPeer.CreatePeerForElement(c)?.GetName() ?? "")];

        static bool Visible(DependencyObject from)
        {
            for (var at = from; at is not null; at = LogicalTreeHelper.GetParent(at))
                if (at is UIElement { Visibility: not Visibility.Visible }) return false;
            return true;
        }

        static List<string> Texts(DependencyObject from) => [.. Below(from).OfType<TextBlock>().Where(Visible).Select(t => t.Text)];

        static List<Control> Controls(DependencyObject from) =>
            [.. Below(from).Where(c => c is ComboBox or CheckBox or ButtonBase or TextBox).Cast<Control>()];

        static IEnumerable<DependencyObject> Below(DependencyObject from)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>())
            {
                yield return child;
                foreach (var deeper in Below(child)) yield return deeper;
            }
        }
    }
}
