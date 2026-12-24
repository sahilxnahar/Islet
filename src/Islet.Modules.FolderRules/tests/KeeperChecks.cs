// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Islet.Core;

namespace Islet.Modules.FolderRules.Tests;

/// <summary>When it looks, what it costs while it waits, and the page.</summary>
internal static partial class Checks
{
    private static void KeeperChecks()
    {
        var (folder, to) = (Box(), Box("out"));
        var rule = new FolderRule { Folder = folder, To = to };
        using (var none = new World())
        {
            none.Keeper.Start();
            Is("with no rule on, nothing is watched and no timer is set", (none.Keeper.Watching, none.Pace.Armed), (0, null));
        }

        using var world = new World(rule);
        Is("nor before it is started", (world.Keeper.Watching, world.Pace.Armed), (0, null));
        Make(folder, "a.txt");
        world.Keeper.Start();
        Is("one folder, watched once", world.Pace.Watched.Keys.Single(), folder);
        Is("it looks when things have settled, not at once", (In(to), Seconds(world.Pace.Armed)), ("", Seconds(Keeper.AfterChange)));
        world.Pace.Pass(Keeper.AfterChange);
        Is("then it does it", In(to), "a.txt");
        Is("and waits for Windows to say something, with no timer", world.Pace.Armed, null);

        Make(folder, "b.txt");
        var began = Stopwatch.GetTimestamp();
        for (var i = 0; i < 10_000; i++) world.Pace.Watched[folder]();
        var each = Stopwatch.GetElapsedTime(began).TotalMicroseconds / 10_000;
        Check("hearing of a change costs next to nothing", each < 20, $"{each:0.0} microseconds");
        world.Pace.Pass(TimeSpan.FromSeconds(10));
        for (var i = 0; i < 1000; i++) world.Pace.Watched[folder]();
        Is("a folder that never stops changing is looked at all the same", Seconds(world.Pace.Armed), Seconds(Keeper.AfterChange) - 10);
        world.Pace.Pass(Keeper.AfterChange);
        Is("done", In(to), "a.txt, b.txt");

        var aged = new FolderRule { Folder = folder, To = to, Days = 3, Name = "aged" };
        world.Switch(aged);
        world.Store.Put(rule.Tidied() with { On = false });
        world.Keeper.Refresh();
        world.Pace.Pass(Keeper.AfterChange);
        Check("a rule about age has the one slow timer", world.Pace.Armed is { } armed && armed <= Keeper.ForAge && armed > Keeper.ForAge - TimeSpan.FromMinutes(5), world.Pace.Armed?.ToString());
        Make(folder, "c.txt");
        for (var i = 0; i < 24; i++) world.Pace.Pass(Keeper.ForAge);
        Is("three days later the file is old, with nobody having touched the folder", In(to), "a.txt, b.txt, c.txt");
        world.Store.Put(aged.Tidied() with { On = false });
        world.Keeper.Refresh();
        Is("the last rule off: nothing is left", (world.Keeper.Watching, world.Pace.Watched.Count, world.Pace.Armed), (0, 0, null));

        world.Switch(rule);
        world.Keeper.Refresh();
        Make(folder, "d.txt");
        world.Keeper.Dispose();
        Is("switched off, the same", (world.Pace.Watched.Count, world.Pace.Armed, In(folder)), (0, null, "d.txt"));

        world.Pace.Holds = true;
        world.Keeper.Start();
        world.Pace.Pass(Keeper.AfterChange);
        world.Keeper.Dispose();
        world.Pace.LetGo();
        Is("switched off just as it was going to begin, it does not", In(folder), "d.txt");

        // The checks themselves take a moment, and the clock goes on meanwhile.
        static int? Seconds(TimeSpan? time) => time is { } t ? (int)Math.Round(t.TotalSeconds) : null;
    }

    private static void AgainChecks()
    {
        var (folder, to) = (Box(), Box("out"));
        using var world = new World(new FolderRule { Folder = folder, To = to });
        var path = Make(folder, "a.txt");
        var open = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        world.Keeper.Start();
        world.Pace.Pass(Keeper.AfterChange);
        var waits = new List<TimeSpan>();
        while (world.Pace.Armed is { } armed && waits.Count < 20)
        {
            waits.Add(armed);
            world.Pace.Pass(armed);
        }

        Is("a file in use is tried again less and less often, and then no more", string.Join(", ", waits.Select(static w => $"{w.TotalMinutes:0}")), "1, 5, 15, 60");
        open.Dispose();
        world.Pace.Watched[folder]();
        world.Pace.Pass(Keeper.AfterChange);
        Is("until something changes", In(to), "a.txt");

        var gone = Box();
        using var other = new World(new FolderRule { Folder = gone, To = to });
        Directory.Delete(gone);
        other.Keeper.Start();
        var id = other.Store.Rules[0].Id;
        Is("a folder that is not there: said, and nothing runs", (other.Keeper.LatelyOf(id)?.Refused is not null, other.Pace.Armed), (true, null));
        Directory.CreateDirectory(gone);
        Make(gone, "b.txt");
        other.Keeper.Refresh();
        other.Pace.Pass(Keeper.AfterChange);
        Is("back again, and looked at", (In(to), other.Keeper.LatelyOf(id)?.Refused), ("a.txt, b.txt", null));
    }

    private static void ApprovedChecks()
    {
        var (folder, to) = (Box(), Box("out"));
        using var world = new World();
        using var module = Module(world);
        module.Start();
        Make(folder, "a.txt");
        Make(folder, "b.txt");
        var rule = new FolderRule { Folder = folder, To = to };
        Plan? plan = null;
        module.Keeper.Preview(rule, p => plan = p, default);
        Is("the plan somebody sees", Names(plan!), "a.txt, b.txt");

        // While they were reading it.
        Make(folder, "c.txt");
        File.Delete(Path.Combine(folder, "b.txt"));
        Make(folder, "b.txt", "another");
        Lately? how = null;
        module.SwitchOn(rule, plan!, doThem: true, h => how = h);
        Is("only what they saw is done", (In(to), In(folder), how?.Done, how?.NotDone), ("a.txt", "b.txt, c.txt", 1, 1));
        world.Pace.Pass(Keeper.AfterChange);
        Is("the rest is the rule's from now on", In(to), "a.txt, b.txt, c.txt");

        var (many, sorted) = (Box(), Box("out"));
        for (var i = 0; i < 80; i++) Make(many, $"{i}.txt");
        rule = new FolderRule { Folder = many, To = sorted };
        module.Keeper.Preview(rule, p => plan = p, default);
        module.SwitchOn(rule, plan!, doThem: true, h => how = h);
        Is("with a yes it may be more than the limit", how?.Done, 80);

        var kept = Box();
        Make(kept, "old.txt");
        rule = new FolderRule { Folder = kept, To = sorted };
        module.Keeper.Preview(rule, p => plan = p, default);
        module.SwitchOn(rule, plan!, doThem: false);
        Make(kept, "new.txt");
        world.Pace.Pass(Keeper.AfterChange);
        Is("for new files only", In(kept), "old.txt");

        module.SaveOff(rule with { Endings = ["txt"] });
        module.Keeper.Preview(rule with { Endings = ["txt"] }, p => plan = p, default);
        Is("another rule by now, it looks at every file again", Names(plan!), "old.txt");
    }

    /// <summary>Something nobody thought of. Whoever waits for an answer still gets one.</summary>
    private static void WrongChecks()
    {
        var (folder, to) = (Box(), Box("out"));
        Make(folder, "a.txt");
        var rule = new FolderRule { Folder = folder, To = to };
        using var world = new World(rule);
        world.Keeper.Start();
        var plan = world.Plan(rule);
        world.Between = static _ => throw new InvalidOperationException("nobody thought of this");
        Lately? how = null;
        world.Keeper.Do(rule.Tidied(), plan, h => how = h);
        world.Between = null;
        Is("the page is told", (how?.Refused is not null, In(folder)), (true, "a.txt"));
        world.Pace.Pass(Keeper.AfterChange);
        Is("and the rule goes on", In(to), "a.txt");
    }

    private static void ModuleChecks()
    {
        using var world = new World();
        var notices = new List<string>();
        using var module = Module(world, notices);
        Is("off by default", module.EnabledByDefault, false);
        Is("off, it offers nothing", module.Commands().Count(), 0);
        module.Start();
        Is("on with no rule, one command that says so", module.Commands().Single().Run(new ModuleCommandContext(IntPtr.Zero, _ => { })), "No rule is switched on.");

        var (folder, to) = (Box(), Box("out"));
        Make(folder, "a.txt");
        var rule = new FolderRule { Name = "Texts", Folder = folder, To = to };
        module.SwitchOn(rule, new Plan(), doThem: true);
        var commands = module.Commands().ToList();
        Is("tidied when asked to", (commands[0].Run(new ModuleCommandContext(IntPtr.Zero, _ => { })), In(to)), (null, "a.txt"));
        Is("and said", notices.LastOrDefault(), "1 file tidied. Texts");
        commands = [.. module.Commands()];
        Is("then there is something to put back", commands[1].Id, "folder-rules.undo");
        commands[1].Run(new ModuleCommandContext(IntPtr.Zero, _ => { }));
        Is("which it does", (In(folder), notices.Last(), module.Commands().Count()), ("a.txt", "1 file is back where it was.", 1));

        module.Store.Tell = false;
        var before = notices.Count;
        Make(folder, "b.txt");
        module.Keeper.LookNow();
        Is("silent if that is what somebody wants", (In(to), notices.Count), ("b.txt", before));
        module.Stop();
        module.Stop();
        Is("stopped twice is stopped", (module.IsOn, world.Pace.Watched.Count), (false, 0));
        foreach (var word in new[] { module.Name, module.Description, module.Glyph }) Check("has its words", word.Length > 0);
    }

    // ---- the page ----

    private static IEnumerable<T> All<T>(DependencyObject under) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(under).OfType<DependencyObject>())
        {
            if (child is UIElement { Visibility: not Visibility.Visible }) continue;
            if (child is T found) yield return found;
            foreach (var deeper in All<T>(child)) yield return deeper;
        }
    }

    private static void Press(DependencyObject page, string label)
    {
        var button = All<Button>(page).FirstOrDefault(b => (string)b.Content == label);
        Check($"there is “{label}”", button is not null, string.Join(", ", All<Button>(page).Select(static b => b.Content)));
        button?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump();
    }

    private static string Said(DependencyObject page) => string.Join(" / ", All<TextBlock>(page).Select(static t => t.Text));

    private static void PageChecks()
    {
        var (folder, to) = (Box(), Box("out"));
        using var world = new World();
        using var module = Module(world);
        module.Start();
        var page = (FolderRulesView)module.CreateWorkspaceView();
        for (var i = 0; i < 3; i++) Make(folder, $"{i}.txt");

        Press(page, "New rule");
        var editor = (RuleEditor)page.Front!;
        Press(page, "See what it would do");
        Is("an empty rule goes no further", (page.Front == editor, editor.Wrong), (true, "Choose the folder to tidy."));
        editor.Fields.Folder.Text = folder;
        editor.Fields.To.Text = to;
        editor.Fields.Days.Text = "soon";
        Press(page, "See what it would do");
        Is("nor one with a word for a number", editor.Wrong, "Sizes and days have to be numbers.");
        editor.Fields.Days.Text = "";
        editor.Fields.Least.Text = "0.000001";
        Is("half a rule is work", page.IsHoldingWork, true);
        Press(page, "See what it would do");
        Is("nothing was done yet, and no rule is there", (In(to), module.Store.Rules.Count), ("", 0));
        Check("every file is in the list", All<ListBox>(page).Single().Items.Count == 3 && Said(page).Contains("3 files would be moved:", StringComparison.Ordinal), Said(page));
        Press(page, "Change the rule");
        Is("back to what was written", ((RuleEditor)page.Front!).Fields.Folder.Text, folder);
        Press(page, "See what it would do");
        Press(page, "Switch it on and do this to 3 files");
        Is("now it is done, and the rule is on", (In(to), module.Store.Active().Count, page.NewsText), ("0.txt, 1.txt, 2.txt", 1, "3 files tidied."));

        module.Keeper.LookAtRuns(module.History.Runs, _ => { });
        Press(page, "Show the files");
        Check("the history has them", Said(page).Contains(Path.Combine(to, "1.txt"), StringComparison.Ordinal));
        Press(page, "Undo");
        Is("undone from the page", (In(folder), page.NewsText), ("0.txt, 1.txt, 2.txt", "3 files are back where they were."));

        // The switch: off at once, on by way of the list.
        var on = All<CheckBox>(page).Single();
        on.IsChecked = false;
        Pump();
        Is("off at once", module.Store.Active().Count, 0);
        Make(folder, "3.txt");
        page = (FolderRulesView)module.CreateWorkspaceView();
        All<CheckBox>(page).Single().IsChecked = true;
        Pump();
        Is("on leads to the list first", (page.Front is PlanView, module.Store.Active().Count), (true, 0));
        Press(page, "Switch it on for new files only");
        Is("and there it is on, with nothing moved", (module.Store.Active().Count, In(to)), (1, ""));

        // Every button and field says which rule it is about, for somebody who hears the page.
        module.SaveOff(new FolderRule { Name = "Second", Folder = folder, Do = Deed.Recycle, Days = 9 });
        page = (FolderRulesView)module.CreateWorkspaceView();
        var names = All<Control>(page).Where(static c => c is Button or CheckBox or TextBox or ComboBox).Select(AutomationProperties.GetName).ToList();
        Check("everything has a name", names.TrueForAll(static n => n.Length > 0));
        Is("and no two have the same", string.Join(" / ", names.GroupBy(static n => n).Where(static g => g.Count() > 1).Select(static g => g.Key)), "");
        page.Edit(new FolderRule(), isNew: true);
        Pump();
        names = [.. All<Control>((DependencyObject)page.Front!).Where(static c => c is Button or CheckBox or TextBox or ComboBox).Select(AutomationProperties.GetName)];
        Check("in the editor as well", names.Count > 15 && names.TrueForAll(static n => n.Length > 0), string.Join(", ", names));
        Press(page, "Cancel");

        Press(page, "Delete");
        Is("delete asks first", module.Store.Rules.Count, 2);
        Press(page, "Delete the rule for good");
        Is("and then it does", module.Store.Rules.Count, 1);

        module.Store.Limit = 25;
        var settings = (FolderRulesSettingsView)module.CreateSettingsView();
        All<ComboBox>(settings).Single().SelectedIndex = 0;
        All<CheckBox>(settings).Single().IsChecked = false;
        Is("what is chosen is kept", (RuleStore.Load().Limit, RuleStore.Load().Tell), (10, false));

        foreach (var example in Examples.All(folder, to)) Is($"ready-made: {example.Name}", example.Tidied().Missing(), null);
        world.Pace.Holds = true;
        page.Edit(new FolderRule { Folder = folder, To = to }, isNew: true);
        Press(page, "See what it would do");
        Press(page, "Back");
        world.Pace.LetGo();
        Is("a list that comes too late changes nothing", page.Front, null);
    }

    /// <summary>What must not be in the source at all.</summary>
    private static void SourceChecks()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Islet.slnx"))) root = Path.GetDirectoryName(root);
        if (root is null)
        {
            Console.WriteLine("        not tried: the source is not here");
            return;
        }

        var source = Directory.GetFiles(Path.Combine(root, "src", "Islet.Modules.FolderRules"), "*.cs").ToDictionary(static f => Path.GetFileName(f), File.ReadAllText);
        string With(string pattern) => string.Join(", ", source.Where(s => Regex.IsMatch(s.Value, pattern)).Select(static s => s.Key).Order());
        Is("nothing that could replace or copy a file", With(@"MoveFile|CopyFile|REPLACE|FileMode\.(Create|Truncate)|\.CopyTo\((?!new Span)"), "");
        Is("one place that deletes a file, the bin's own note", With(@"File\.Delete\("), "Recycler.cs");
        Is("one that removes a folder, and only an empty one", (With(@"Directory\.Delete\("), With(@"recursive: true")), ("Runner.cs", ""));
        Is(".NET moves only the rules' own file", With(@"File\.(Move|Copy|Replace)\("), "History.cs, RuleStore.cs");
        Is("no network", With(@"Http|Socket|WebRequest"), "");
        Is("nothing is opened or started", With(@"Process\.Start|ShellExecute"), "");
        Is("the log has no names of files in it", With(@"Log\.Write\([^;]*(\.Path|\.Name\b(?!\})|From|\bto\b\}|folder\})"), "");
        Is("one timer", string.Join(", ", source.Where(static s => s.Value.Contains("new DispatcherTimer(", StringComparison.Ordinal)).Select(static s => s.Key).Order()), "FolderNotice.cs, Pace.cs");
    }
}
