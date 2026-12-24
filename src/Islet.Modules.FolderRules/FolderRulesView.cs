// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.FolderRules;

/// <summary>
/// The page: the rules with their switches, some ready-made ones, and what was done with a way
/// back. Writing a rule and looking at what it would do happen in the same place.
/// </summary>
internal sealed class FolderRulesView : UserControl, IRetainsWork
{
    private const int MostRuns = 15, MostFiles = 200;

    private readonly FolderRulesModule _module;
    private readonly TextBlock _off = Look.Hint(Tr("This is switched off, so none of these rules does anything. The switch is under Settings, at the top of this page."));
    private readonly TextBlock _trouble = Look.Text("", "Warn");
    private readonly TextBlock _news = Look.Text("", "Muted");
    private readonly StackPanel _list = new(), _rows = new(), _runs = new();
    private readonly ContentControl _front = new() { Focusable = false };
    private readonly ScrollViewer _scroll;

    /// <summary>What an undo would come to, for each run that was looked at.</summary>
    private Dictionary<Guid, List<(Entry File, NoUndo? Why)>> _back = [];

    private Guid? _deleting;
    private Guid? _opened;
    private bool _following;

    internal FolderRulesView(FolderRulesModule module)
    {
        _module = module;
        var root = new StackPanel { Margin = new Thickness(0, 0, 12, Space.Xl) };
        _off.Margin = new Thickness(0, 0, 0, Space.Md);
        root.Children.Add(_off);
        root.Children.Add(_trouble);
        root.Children.Add(_news);
        root.Children.Add(_list);
        root.Children.Add(_front);

        var rules = Look.Card(_list, Tr("YOUR RULES"));
        var add = Look.Button(Tr("New rule"), null, () => Edit(new FolderRule(), isNew: true), primary: true);
        add.Tag = "new"; // Not translated: found by this again.
        add.HorizontalAlignment = HorizontalAlignment.Left;
        rules.Children.Add(add);
        rules.Children.Add(_rows);

        var ready = Look.Card(_list, Tr("READY-MADE"));
        ready.Children.Add(Look.Hint(Tr("Each opens so that you can change it, and shows what it would do before you switch it on.")));
        foreach (var example in Examples.All(NativeMethods.DownloadsFolder(), Environment.GetFolderPath(Environment.SpecialFolder.MyPictures))) ready.Children.Add(ExampleRow(example));

        var history = Look.Card(_list, Tr("WHAT WAS DONE"));
        history.Children.Add(_runs);

        Look.Say(_news, null);
        Content = _scroll = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = root,
        };

        // Only while somebody can see it. Pages are kept, and a hidden one must cost nothing.
        IsVisibleChanged += (_, _) => Follow(IsVisible);
        Unloaded += (_, _) => Follow(false);
        Show();
    }

    public bool IsHoldingWork => _front.Content is RuleEditor { HasChanges: true } or PlanView;

    internal object? Front => _front.Content;

    internal string NewsText => _news.Text;

    private void Follow(bool on)
    {
        if (on == _following) return;
        _following = on;
        if (on)
        {
            // A folder that was gone may be back, and somebody is looking.
            _module.Changed += Show;
            _module.Keeper.Refresh();
            Show();
        }
        else
        {
            _module.Changed -= Show;
            _deleting = null;
        }
    }

    // ---- the list ----

    private void Show()
    {
        var focused = (Keyboard.FocusedElement as FrameworkElement)?.Tag as string;
        var store = _module.Store;
        _off.Visibility = _module.IsOn ? Visibility.Collapsed : Visibility.Visible;
        Look.Say(_trouble, store.SaveFailed ? Tr("Islet could not save this. What you see works until Islet is closed, and not after.") : store.Trouble);

        _rows.Children.Clear();
        if (store.Rules.Count == 0) _rows.Children.Add(Look.Hint(Tr("None yet. Write one, or begin with one of the ready-made ones below.")));
        else if (store.Rules.Count > 1) _rows.Children.Add(Look.Hint(Tr("A file goes to the first rule it fits, from the top.")));
        for (var i = 0; i < store.Rules.Count; i++) _rows.Children.Add(Row(store.Rules[i], i, store.Rules.Count));
        ShowRuns();

        // Every row has just been built again. Whoever pressed a button with the keyboard stays on it.
        if (focused is not null && _front.Content is null) (Find(_list, focused) ?? Find(_list, "new"))?.Focus();
    }

    private (string Text, string Ink) Standing(FolderRule rule)
    {
        if (rule.On && !_module.Store.IsSeen(rule)) return (Tr("Waiting for you. This rule was not switched on on this PC, or was changed by something other than this page. It does nothing until you have looked at it."), "Warn");
        if (!rule.On) return (Tr("Switched off."), "Muted");
        if (!_module.IsOn) return (Tr("On, once folder rules are."), "Muted");
        if (_module.Keeper.LatelyOf(rule.Id) is not { } lately) return (Tr("On. It looks when something in the folder changes."), "Muted");
        if (lately.Refused is { } refused) return (Tr($"Does nothing for now. {refused}"), "Warn");
        return lately.Asking > 0 ? (Wording.Asks(rule, lately.Asking), "Warn") : (Wording.Went(lately), lately.NotDone > 0 ? "Warn" : "Muted");
    }

    private Border Row(FolderRule rule, int at, int count)
    {
        var name = Wording.NameOf(rule);
        var (standing, ink) = Standing(rule);
        var runs = rule.On && _module.Store.IsSeen(rule);

        var on = new CheckBox { Style = Look.Find("Switch"), IsChecked = runs, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, Space.Md, 0), Tag = $"switch {rule.Id}" };
        AutomationProperties.SetName(on, name);
        AutomationProperties.SetHelpText(on, standing);

        // On leads to the list of what it would do, and it is on when somebody says so there.
        on.Checked += (_, _) => Dispatcher.BeginInvoke(() => SeeWhat(rule));
        on.Unchecked += (_, _) => Dispatcher.BeginInvoke(() => _module.SwitchOff(rule));

        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = name, Style = Look.Find("SubHeading"), TextWrapping = TextWrapping.Wrap });
        if (rule.Name.Length > 0) words.Children.Add(Look.Text(Wording.What(rule)));
        words.Children.Add(Look.Text(string.Join("  ·  ", Wording.Which(rule)), "InkSoft", Look.Secondary));
        var status = Look.Text(standing, ink, Look.Secondary);
        status.Margin = new Thickness(0, Space.Xs, 0, Space.Sm);
        words.Children.Add(status);

        var buttons = new WrapPanel();
        var waits = (rule.On && !runs) || _module.Keeper.LatelyOf(rule.Id) is { Asking: > 0 };
        Add(Tr("See what it would do"), "look", () => SeeWhat(rule), waits);
        Add(Tr("Change"), "edit", () => Edit(rule, isNew: false));
        if (at > 0) Add(Tr("Move up"), "up", () => _module.Move(rule, -1));
        if (at < count - 1) Add(Tr("Move down"), "down", () => _module.Move(rule, 1));
        var sure = _deleting == rule.Id;
        Add(sure ? Tr("Delete the rule for good") : Tr("Delete"), "delete", () => Delete(rule));
        if (sure) Add(Tr("Keep"), "keep", () => { _deleting = null; Show(); });
        words.Children.Add(buttons);

        var row = new DockPanel();
        DockPanel.SetDock(on, Dock.Left);
        row.Children.Add(on);
        row.Children.Add(words);
        return Under(row);

        void Add(string label, string what, Action click, bool primary = false)
        {
            var button = Look.Button(label, $"{label}: {name}", click, primary);
            button.Tag = $"{what} {rule.Id}";
            button.Margin = new Thickness(0, 0, Space.Sm, Space.Xs);
            buttons.Children.Add(button);
        }
    }

    private static Border Under(UIElement row)
    {
        var border = new Border { Child = row, Padding = new Thickness(0, Space.Md, 0, Space.Xs), Margin = new Thickness(0, Space.Md, 0, 0), BorderThickness = new Thickness(0, 1, 0, 0) };
        border.SetResourceReference(Border.BorderBrushProperty, "Line");
        return border;
    }

    private DockPanel ExampleRow(FolderRule example)
    {
        var name = example.Name;
        var open = Look.Button(Tr("Open", "a ready-made rule"), Tr($"Open {name}"), () => Edit(example with { Id = Guid.NewGuid() }, isNew: true));
        open.Margin = new Thickness(Space.Md, 0, 0, 0);
        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = name, Style = Look.Find("SubHeading"), TextWrapping = TextWrapping.Wrap });
        words.Children.Add(Look.Text(Wording.What(example), "InkSoft"));
        var row = new DockPanel { Margin = new Thickness(0, Space.Md, 0, 0) };
        DockPanel.SetDock(open, Dock.Right);
        row.Children.Add(open);
        row.Children.Add(words);
        return row;
    }

    private void News(string? text) => Look.Say(_news, text);

    private void Delete(FolderRule rule)
    {
        var name = Wording.NameOf(rule);
        if (_deleting != rule.Id)
        {
            _deleting = rule.Id;
            News(Tr($"Press again to delete {name}. No file is touched, and what it did can still be undone."));
            Show();
            return;
        }

        _deleting = null;
        _module.Remove(rule);
        News(Tr($"{name} is deleted."));
    }

    // ---- what was done ----

    private void ShowRuns()
    {
        var runs = _module.History.Runs.Reverse().Where(static r => r.Files.Any(static f => f.State is EntryState.Done or EntryState.Undone)).Take(MostRuns).ToList();
        Draw(runs);
        if (_following && runs.Exists(static r => r.Done > 0)) _module.Keeper.LookAtRuns(runs, found =>
        {
            _back = found;
            if (_following) Draw(runs);
        });
    }

    private void Draw(List<Run> runs)
    {
        var focused = (Keyboard.FocusedElement as FrameworkElement)?.Tag as string;
        _runs.Children.Clear();
        if (runs.Count == 0)
        {
            _runs.Children.Add(Look.Hint(Tr("Nothing yet. Everything the rules do is listed here, and can be undone.")));
            return;
        }

        foreach (var run in runs) _runs.Children.Add(RunRow(run));
        var clear = Look.Button(Tr("Forget all this"), Tr("Forget what was done. It cannot be undone from here after that."), () =>
        {
            _module.History.Clear();
            News(Tr("Forgotten. The files stay where they are."));
            Show();
        });
        clear.HorizontalAlignment = HorizontalAlignment.Left;
        clear.Margin = new Thickness(0, Space.Lg, 0, 0);
        _runs.Children.Add(clear);
        _runs.Children.Add(Look.Hint(Tr("Kept for 90 days at most, on this PC only, and never part of a backup.")));
        if (focused is not null && _front.Content is null) Find(_runs, focused)?.Focus();
    }

    private Border RunRow(Run run)
    {
        var title = Wording.Of(run, _module.Store.Find(run.Rule), _module.Pace.UtcNow);
        var words = new StackPanel();
        words.Children.Add(Look.Text(title));

        var known = _back.GetValueOrDefault(run.Id);
        var can = known?.Count(static f => f.Why is null) ?? run.Done;
        var not = known?.Count(static f => f.Why is not null) ?? 0;
        var state = run.Done == 0 ? Tr("Undone.")
            : can == 0 ? Tr("Can no longer be undone.")
            : not > 0 ? Plural(can, $"{can} file can still be put back.", $"{can} files can still be put back.") : "";
        if (state.Length > 0) words.Children.Add(Look.Text(state, "Muted", Look.Secondary));

        var buttons = new WrapPanel { Margin = new Thickness(0, Space.Sm, 0, 0) };
        if (run.Done > 0 && can > 0)
        {
            var undo = Look.Button(Tr("Undo"), Tr($"Undo: {title}"), () => _module.Undo(run, (after, left) => News(Wording.Undone(after, left.Count))));
            undo.Tag = $"undo {run.Id}";
            buttons.Children.Add(undo);
        }

        var open = _opened == run.Id;
        var files = Look.Button(open ? Tr("Hide the files") : Tr("Show the files"), open ? Tr($"Hide the files: {title}") : Tr($"Show the files: {title}"), () =>
        {
            _opened = open ? null : run.Id;
            Show();
        });
        files.Tag = $"files {run.Id}";
        buttons.Children.Add(files);
        words.Children.Add(buttons);

        if (open)
        {
            var shown = run.Files.Where(static f => f.State is EntryState.Done or EntryState.Undone).ToList();
            foreach (var file in shown.Take(MostFiles))
            {
                var why = known?.Find(f => f.File == file).Why;
                var line = Look.Hint(run.Did switch
                {
                    Deed.Recycle => file.From,
                    Deed.Rename => $"{file.From}  →  {Path.GetFileName(file.To)}",
                    _ => $"{file.From}  →  {file.To}",
                } + (file.State == EntryState.Undone ? "  –  " + Tr("Undone.") : why is { } reason ? "  –  " + Wording.Of(reason) : ""));
                line.MaxWidth = double.PositiveInfinity;
                words.Children.Add(line);
            }

            var more = shown.Count - MostFiles;
            if (more > 0) words.Children.Add(Look.Hint(Plural(more, $"And {more} more.", $"And {more} more.")));
        }

        return Under(words);
    }

    // ---- in front of the list ----

    internal void Edit(FolderRule rule, bool isNew)
    {
        if (isNew && _module.Store.Rules.Count >= FolderRule.MostRules)
        {
            News(Tr($"There are {FolderRule.MostRules} rules already, which is as many as there can be."));
            return;
        }

        var editor = new RuleEditor(rule, isNew,
            draft => InFront(new PlanView(_module, draft, said => Back(draft, said), () => Edit(draft, isNew))),
            draft =>
            {
                _module.SaveOff(draft);
                var name = Wording.NameOf(draft);
                Back(draft, Tr($"{name} is saved, switched off."));
            },
            () => Back(rule, null));
        InFront(editor);
        editor.Begin();
    }

    /// <summary>What a rule that is there already would do.</summary>
    internal void SeeWhat(FolderRule rule) => InFront(new PlanView(_module, rule, said => Back(rule, said), null));

    private void InFront(object view)
    {
        (_front.Content as PlanView)?.Leave();
        _deleting = null;
        News(null);
        _front.Content = view;
        _list.Visibility = Visibility.Collapsed;
        _scroll.ScrollToTop();
        if (view is PlanView plan) Dispatcher.BeginInvoke(() => plan.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)));
    }

    private void Back(FolderRule rule, string? said)
    {
        (_front.Content as PlanView)?.Leave();
        _front.Content = null;
        _list.Visibility = Visibility.Visible;
        News(said);
        Show();

        // Not translated: found by this again.
        Dispatcher.BeginInvoke(() => (Find(_list, $"edit {rule.Id}") ?? Find(_list, "new"))?.Focus());
    }

    internal static FrameworkElement? Find(DependencyObject under, string tag)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(under).OfType<DependencyObject>())
        {
            if (child is FrameworkElement { Tag: string own } found && own == tag) return found;
            if (Find(child, tag) is { } deeper) return deeper;
        }

        return null;
    }
}

/// <summary>How much may be done without asking, and what never happens.</summary>
internal sealed class FolderRulesSettingsView : UserControl
{
    internal FolderRulesSettingsView(FolderRulesModule module)
    {
        var page = new StackPanel();
        Content = page;

        var ask = Look.Card(page, Tr("WHEN TO ASK"));
        ask.Children.Add(Look.Labelled(Tr("A rule may touch this many files in an hour without asking"), Look.Choice(Tr("Files a rule may touch without asking"), RuleStore.Limits, module.Store.Limit, Wording.Files, limit =>
        {
            module.Store.Limit = limit;
            module.Store.Save();
        })));
        ask.Children.Add(Look.Hint(Tr("If it finds more, it does nothing and shows you the list first.")));
        ask.Children.Add(Look.Tick(Tr("Say so each time files were tidied, with an Undo button"), module.Store.Tell, tell =>
        {
            module.Store.Tell = tell;
            module.Store.Save();
        }));

        var never = Look.Card(page, Tr("WHAT A RULE NEVER DOES"));
        foreach (var line in new[]
            {
                Tr("It never replaces a file. If the name is taken, the file gets a number."),
                Tr("It never deletes a file for good. The Recycle Bin is as far as it goes, and not even that if Windows would delete something to make room."),
                Tr("It leaves alone what is still being downloaded or open in a program, what is hidden, shortcuts, and files that are only online."),
                Tr("It does not go into folders of Windows, of programs or of Git, and does not follow a link to another place."),
                Tr("It touches each file once. What you put back, or take out of the Recycle Bin, stays where you put it."),
                Tr("A rule from a backup does nothing until you have looked at it on this PC."),
            }) never.Children.Add(Look.Hint(line));
    }
}
