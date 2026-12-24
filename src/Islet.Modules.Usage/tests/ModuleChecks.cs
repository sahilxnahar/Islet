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

namespace Islet.Modules.Usage.Tests;

internal static partial class Checks
{
    private static string ChoicesFile => Path.Combine(UsageStore.Folder, "choices.dat");

    private static void Clean()
    {
        UsageStore.DeleteDays();
        File.Delete(ChoicesFile);
        File.Delete(UsageOptions.FilePath);
        File.Delete(UsageOptions.FilePath + ".bak");
    }

    private static (UsageModule Module, FakeDesk Desk) Module()
    {
        var desk = new FakeDesk(new DateTime(2027, 1, 11, 10, 0, 0), London);
        return (new UsageModule { OpenDesk = () => desk, ShowsNotice = false, LocalToday = static () => Monday }, desk);
    }

    private static void ModuleChecks()
    {
        Console.WriteLine("The module");
        Clean();

        Check("the data folder is a throwaway one", Log.Directory.Contains("islet-checks", StringComparison.Ordinal));

        var opened = 0;
        var idle = new UsageModule
        {
            OpenDesk = () =>
            {
                opened++;
                return new FakeDesk(DateTime.UtcNow, London);
            },
        };
        Check("off for a new install", !idle.EnabledByDefault);
        _ = idle.CreateWorkspaceView();
        _ = idle.CreateSettingsView();
        Check("off, it asks Windows nothing, writes nothing and offers nothing, even with its pages open",
            opened == 0 && !File.Exists(UsageOptions.FilePath) && !idle.Commands().Any() && UsageStore.Days().Count == 0);

        var (module, desk) = Module();
        module.Start();
        module.Start();
        desk.Open(Editor);
        desk.Work(M(10));
        Same("on, it counts", module.Day(Monday)!.Spent(Editor), M(10));

        Check("the palette can open the page and pause", module.Commands().Select(c => c.Id).SequenceEqual(["usage.show", "usage.pause"]));
        string? page = null;
        module.Commands().First().Run(new ModuleCommandContext(IntPtr.Zero, name => page = name));
        Check("the page is opened by its name", page == module.Name);
        Check("no app is named in a command", module.Commands().All(c => !(c.Title + c.Subtitle + c.Keywords).Contains("Editor", StringComparison.Ordinal)));

        module.Commands().Last().Run(default);
        desk.Work(H(1));
        Same("paused, it stops", module.Day(Monday)!.Total, M(10));
        module.Stop();
        Check("stopped, it lets go of Windows", desk is { Disposed: true, IsWaiting: false } && !Shortcuts().Any());

        (module, desk) = Module();
        module.Start();
        desk.Open(Editor);
        desk.Work(H(1));
        Same("and is still paused after a restart", module.Day(Monday)!.Total, M(10));
        Check("there is a shortcut to pause, without a key", Shortcuts().Single() is { Action.Id: "usage.pause", Current.IsEmpty: true });
        module.Commands().Last().Run(default);
        desk.Work(M(5));
        Same("carried on, it counts again", module.Day(Monday)!.Total, M(15));

        UsageStore.Save(Monday.AddDays(-3), Stored(Monday));
        desk.Open(Browser);
        desk.Work(M(5));
        module.Limit(Editor.Key, 60);
        Check("leaving an app out works", module.LeaveOut(Editor));
        desk.Open(Editor);
        desk.Work(M(30));
        Check("it is gone from today and from the days before, and is not counted again",
            module.Day(Monday)!.Spent(Editor) == TimeSpan.Zero && Stored(Monday.AddDays(-3)).Total == TimeSpan.Zero && module.Day(Monday)!.Spent(Browser).Is(M(5)));
        Check("its limit went too", UsageStore.LoadChoices()!.Limits.Count == 0);
        module.CountAgain(Editor.Key);
        desk.Work(M(2));
        Same("and it can be let back in", module.Day(Monday)!.Spent(Editor), M(2));

        Check("an app is found by its name, its file name or its path",
            module.Find("editor")?.Key == Editor.Key && module.Find("EDITOR.exe") == Editor && module.Find(@"C:\a\thing.exe")?.Key == "thing.exe" && module.Find("a|b") is null);
        module.Stop();

        File.WriteAllText(ChoicesFile, "damaged");
        (module, desk) = Module();
        module.Start();
        desk.Open(Browser);
        desk.Work(M(30));
        Check("with the list of what to leave out unreadable, nothing is counted", module.Engine is null && module.Choices is null);
        module.StartNewLists();
        desk.Open(Browser);
        desk.Work(M(1));
        Check("until somebody says to start a new one", module.Engine is not null && UsageStore.LoadChoices() is not null);
        module.Stop();
        module.Stop();

        module = Module().Module;
        Check("what was recorded can be deleted while it is off", UsageStore.Days().Count > 0 && module.DeleteEverything() && UsageStore.Days().Count == 0);

        static IEnumerable<ShortcutBinding> Shortcuts() => ShortcutRegistry.Shared.Bindings.Where(b => b.Action.Id.StartsWith("usage.", StringComparison.Ordinal));
    }

    // ---- the pages ----

    private static void PageChecks()
    {
        Console.WriteLine("The pages");
        Clean();

        var (module, desk) = Module();
        var page = (UsageView)module.CreateWorkspaceView();
        Check("off, the page says so, and what would be recorded",
            Texts(page).Any(t => t.StartsWith("This is switched off", StringComparison.Ordinal) && t.Contains("Never what is in the window", StringComparison.Ordinal)) && Texts(page).Contains("Nothing is recorded here."));
        Check("and has nothing to pause", !Names(Controls(page).Where(Visible)).Contains("Pause counting"));

        UsageStore.Save(Monday.AddDays(-1), Record((Player, 90), (Editor, 30)));
        UsageStore.Save(Monday.AddDays(-4), Record((Player, 60)));
        module.Start();
        desk.Open(Editor);
        desk.Work(M(80));
        desk.Open(Browser);
        desk.Work(M(40));
        page.Show();
        var texts = Texts(page);
        Check("today is there, longest first", texts.Contains("Today") && texts.Contains("2 h") && texts.IndexOf("Editor") < texts.IndexOf("Browser") && texts.Contains("1 h 20 min"), string.Join(" | ", texts));
        Check("the bars are in proportion", Bars().SequenceEqual([1, 0.5]), string.Join(' ', Bars()));

        var browser = Controls(page).OfType<Button>().Single(b => Names([b])[0] == "Options for Browser");
        desk.Work(M(60));
        page.Show();
        Check("when the order changes the rows move, and are the same rows",
            Texts(page).IndexOf("Browser") < Texts(page).IndexOf("Editor") && ReferenceEquals(browser, Controls(page).OfType<Button>().Single(b => Names([b])[0] == "Options for Browser")));

        Press("The day before");
        Check("the day before", Texts(page).Contains("Yesterday") && Texts(page).Contains("Player"));
        Press("The day before");
        Check("a day with nothing says so", Texts(page).Contains("Saturday 9 January") && Texts(page).Contains("Nothing is recorded here."), string.Join(" | ", Texts(page)));
        Press("Go to today");
        Check("and back to today", Texts(page).Contains("Today") && !Controls(page).OfType<Button>().Single(b => Names([b])[0] == "The day after").IsEnabled);

        Select("By week");
        Check("the week begins on this country's first day", Texts(page).Contains("This week") && !Texts(page).Contains("Player"));
        Press("The week before");
        Check("the week before adds its days up", Texts(page).Contains("Last week") && Texts(page).Contains("3 h") && Texts(page).Contains("2 h 30 min"), string.Join(" | ", Texts(page)));
        Check("says how much that is a day", Texts(page).Any(t => t.StartsWith("About 1 h 30 min on each of the 2 days", StringComparison.Ordinal)));
        Check("and lists each of them", Texts(page).Contains("Thursday 7 January") && Texts(page).Contains("Sunday 10 January"));
        Press("Show Thursday 7 January");
        Check("one of them can be opened", Texts(page).Contains("Thursday 7 January") && Texts(page).Contains("1 h") && !Texts(page).Contains("EACH DAY"), string.Join(" | ", Texts(page)));
        Press("Go to today");

        // ---- options ----

        Press("Options for Editor");
        Controls(page).OfType<ComboBox>().Single(c => Names([c])[0] == "Daily limit for Editor").SelectedIndex = 1;
        page.Show();
        Check("a limit can be set on the page, and is shown there", module.Choices!.Limits[Editor.Key] == 15 && Texts(page).Contains("1 h 5 min over your limit of 15 min"), string.Join(" | ", Texts(page)));
        CheckControls("the page", page);

        Press("Leave out Editor");
        Check("leaving out asks first", module.Choices.LeftOut.Count == 0 && Texts(page).Any(t => t.Contains("cannot be undone", StringComparison.Ordinal)));
        Press("Cancel");
        Check("and can be thought better of", module.Choices.LeftOut.Count == 0);
        Press("Leave out Editor");
        Press("Leave it out and delete");
        page.Show();
        Check("and is done when it is said twice", module.Choices.LeftOut.ContainsKey(Editor.Key) && !Texts(page).Contains("Editor"));

        Press("Pause counting");
        page.Show();
        Check("paused, the page says so and offers to carry on", module.Options.Paused && Names(Controls(page).Where(Visible)).Contains("Carry on counting"));
        Press("Carry on counting");

        for (var n = 10; n < 40; n++)
        {
            desk.Open(new ProgramId($"p{n}.exe", $"Program {n}"));
            desk.Work(S(10 * n));
        }

        page.Show();
        Check("a long list is cut short", Rows() == 12, $"{Rows()}");
        Press("Show all 31 apps");
        Check("and can be had whole", Rows() == 31, $"{Rows()}");

        desk.Work(H(24));
        page.Show();
        Check("left open past midnight on today, it goes on with today", Texts(page).Contains("Today") && Rows() == 1, $"{Rows()}");

        // ---- settings ----

        module.Limit(Browser.Key, 45);
        var settings = (UsageSettingsView)module.CreateSettingsView();
        Check("the settings say what is and is not recorded", Texts(settings).Any(t => t.Contains("Never the title of a window", StringComparison.Ordinal)));
        Check("and list what is left out and limited", Texts(settings).Contains("Editor (editor.exe)") && Texts(settings).Contains("Browser: 45 min a day"), string.Join(" | ", Texts(settings)));
        CheckControls("the settings", settings);

        page = null!;
        Toggle(settings, "Pause counting, until this is unticked");
        Check("a pause ticked by a screen reader pauses", module.Options.Paused && UsageOptions.Load().Paused);
        Toggle(settings, "Pause counting, until this is unticked");
        Toggle(settings, "Keep counting while a film or a call keeps the screen on");
        Check("and so do the others", !UsageOptions.Load().Paused && UsageOptions.Load().CountWhileScreenHeldOn);

        var kept = UsageStore.Days().Count;
        Controls(settings).OfType<ComboBox>().Single(c => Names([c])[0] == "How long to keep the record").SelectedIndex = 0;
        Check("a shorter time is saved, says what will go, and deletes nothing yet",
            UsageOptions.Load().KeepDays == 7 && UsageStore.Days().Count == kept && kept > 0);

        Controls(settings).OfType<TextBox>().Single().Text = "Browser";
        PressOn(settings, "Leave out the app that was typed, and delete its record");
        settings.Show();
        Check("an app can be left out by typing its name", module.Choices.LeftOut.ContainsKey(Browser.Key) && Texts(settings).Contains("Browser (browser.exe)"));
        PressOn(settings, "Count Editor again");
        Check("and counted again", !module.Choices.LeftOut.ContainsKey(Editor.Key));

        PressOn(settings, "Delete everything that is recorded");
        Check("deleting everything asks first", UsageStore.Days().Count == kept);
        PressOn(settings, "Delete everything");
        Check("and then deletes every day, but not the list of what is left out",
            UsageStore.Days().Count == 0 && UsageStore.LoadChoices()!.LeftOut.ContainsKey(Browser.Key) && Texts(settings).Contains("Deleted."));
        module.Stop();
        Clean();

        int Rows() => Controls(page).OfType<Button>().Count(b => Visible(b) && Names([b])[0].StartsWith("Options for", StringComparison.Ordinal));

        List<double> Bars() => [.. Below(page).OfType<Border>().Where(b => b.Height == 8 && Visible(b)).Select(b => ((Grid)b.Parent).ColumnDefinitions[0].Width.Value)];

        void Press(string name) => PressOn(page, name);

        void Select(string name)
        {
            ((ISelectionItemProvider)UIElementAutomationPeer
                .CreatePeerForElement(Controls(page).OfType<RadioButton>().Single(b => Names([b])[0] == name)).GetPattern(PatternInterface.SelectionItem)).Select();
            Settle();
        }

        static void Toggle(DependencyObject on, string name) =>
            ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(Controls(on).OfType<CheckBox>().Single(c => Names([c])[0] == name)).GetPattern(PatternInterface.Toggle)).Toggle();
    }

    private static DayRecord Record(params (ProgramId Program, int Minutes)[] parts)
    {
        var record = new DayRecord();
        foreach (var (program, minutes) in parts) record.Add(program, M(minutes));
        return record;
    }

    private static void CheckControls(string where, DependencyObject on)
    {
        var shown = Controls(on).Where(Visible).ToList();
        var names = Names(shown);
        Check($"{where}: every control has a name a screen reader can say", names.TrueForAll(n => n.Trim().Length > 0));
        Check($"{where}: no two have the same one", names.Distinct(StringComparer.Ordinal).Count() == names.Count, string.Join(" | ", names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key)));
        Check($"{where}: every one can be reached with Tab", shown.TrueForAll(c => c is { Focusable: true, IsTabStop: true }));
    }

    private static void PressOn(DependencyObject on, string name)
    {
        ((IInvokeProvider)UIElementAutomationPeer
            .CreatePeerForElement(Controls(on).OfType<Button>().Single(b => Visible(b) && Names([b])[0] == name)).GetPattern(PatternInterface.Invoke)).Invoke();
        Settle();
    }

    /// <summary>A press through UI Automation happens a moment later.</summary>
    private static void Settle() => Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);

    private static List<string> Names(IEnumerable<Control> controls) =>
        [.. controls.Select(c => UIElementAutomationPeer.CreatePeerForElement(c)?.GetName() ?? "")];

    private static bool Visible(DependencyObject from)
    {
        for (var at = from; at is not null; at = LogicalTreeHelper.GetParent(at))
            if (at is UIElement { Visibility: not Visibility.Visible }) return false;
        return true;
    }

    private static List<string> Texts(DependencyObject from) => [.. Below(from).OfType<TextBlock>().Where(Visible).Select(t => t.Text)];

    private static List<Control> Controls(DependencyObject from) =>
        [.. Below(from).Where(c => c is ComboBox or CheckBox or ButtonBase or TextBox).Cast<Control>()];

    private static IEnumerable<DependencyObject> Below(DependencyObject from)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var deeper in Below(child)) yield return deeper;
        }
    }
}
