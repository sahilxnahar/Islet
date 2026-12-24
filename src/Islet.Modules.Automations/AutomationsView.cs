// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Automations;

/// <summary>How one rule stands: what its row says under the sentence, and which button goes with it.</summary>
internal readonly record struct Standing(string Text, Standing.Kind Is)
{
    internal enum Kind
    {
        Fine,

        /// <summary>It came from somewhere else and does nothing until it is allowed.</summary>
        ToAllow,

        /// <summary>It went off too often.</summary>
        Stopped,

        /// <summary>Part of it is missing, or it failed last time.</summary>
        Trouble,
    }

    /// <param name="paths">What was found out about the files the rules open. A path nobody has looked at yet is not in it.</param>
    internal static Standing Of(AutomationsModule module, Rule rule, IReadOnlyDictionary<string, string?> paths)
    {
        if (!module.Store.IsAllowed(rule))
        {
            var what = rule.Do.Where(s => s.Do == StepKind.Open).Select(s => "opens " + s.Path)
                .Concat(rule.Do.Where(s => s.Do == StepKind.Command && KnownCommands.WatchesOrListens(s.Command)).Select(s => $"does “{s.Title}”"));
            return new($"Waiting for you. This rule was not made on this PC, or was changed by something other than this page, and it {Wording.Join([.. what])}. " +
                       "It does nothing until you allow it.", Kind.ToAllow);
        }

        if (module.Runs.Of(rule.Id) is { Stopped.Length: > 0 } stopped)
            return new($"Stopped, because {stopped.Stopped}. Something it does may be setting it off again.", Kind.Stopped);

        var gone = rule.Do.Where(s => s.Do == StepKind.Open && paths.GetValueOrDefault(s.Path) is not null)
            .Select(s => $"{Wording.FileName(s.Path)} cannot be opened. {paths[s.Path]}").FirstOrDefault();
        var problem = module.Engine?.Problem(rule) ?? gone;
        if (problem is not null) return new("Does nothing for now. " + problem, Kind.Trouble);

        if (module.Engine is { } engine && engine.IsRunning(rule.Id)) return new("Running now.", Kind.Fine);

        var pc = module.Pc;
        if (module.Engine?.LatelyOf(rule.Id) is { } lately)
        {
            var said = lately.Said.Length > 0 ? $" {lately.Said}" : "";
            return new($"Last {Wording.Ago(lately.Utc, pc.UtcNow, pc.Zone)}. {lately.What}{said}", lately.Failed ? Kind.Trouble : Kind.Fine);
        }

        return module.Runs.Of(rule.Id) is { Utc: { } utc } run
            ? new($"Last {Wording.Ago(utc, pc.UtcNow, pc.Zone)}. {run.What}", run.Failed ? Kind.Trouble : Kind.Fine)
            : new("Has not run yet.", Kind.Fine);
    }
}

/// <summary>
/// The page: the rules, each as a sentence with a switch, and some ready-made ones. Writing one
/// happens in the same place, in <see cref="RuleEditor"/>.
/// </summary>
internal sealed class AutomationsView : UserControl, IRetainsWork
{
    private readonly AutomationsModule _module;
    private readonly TextBlock _off = Look.Hint(
        "This is switched off, so none of these rules does anything. You can still write them. The switch is under Settings, at the top of this page.");

    private readonly TextBlock _trouble = Look.Text("", "Warn");

    /// <summary>What a button has just done, for anybody who cannot see the row change.</summary>
    private readonly TextBlock _news = Look.Text("", "Muted");

    private readonly StackPanel _list = new();
    private readonly StackPanel _rows = new();
    private readonly ContentControl _editing = new() { Focusable = false };
    private readonly ScrollViewer _scroll;

    /// <summary>What was found out about each path. Asked for when the page is opened.</summary>
    private readonly Dictionary<string, string?> _paths = new(StringComparer.OrdinalIgnoreCase);

    private RuleEditor? _editor;

    /// <summary>The rule whose Delete was pressed once.</summary>
    private Guid? _deleting;

    private bool _following;

    internal AutomationsView(AutomationsModule module)
    {
        _module = module;

        var root = new StackPanel { Margin = new Thickness(0, 0, 12, Space.Xl) };
        root.Children.Add(_off);
        root.Children.Add(_trouble);
        root.Children.Add(_list);
        root.Children.Add(_editing);

        var rules = Look.Card(_list, "YOUR RULES");
        var add = Look.Button("New rule", null, () => Edit(null), primary: true);
        add.Tag = "new";
        add.HorizontalAlignment = HorizontalAlignment.Left;
        rules.Children.Add(add);
        rules.Children.Add(_news);
        rules.Children.Add(_rows);

        var ready = Look.Card(_list, "READY-MADE");
        ready.Children.Add(Look.Hint("Added switched off, so that you can look at one and change it before it does anything."));
        foreach (var example in Examples.All) ready.Children.Add(ExampleRow(example));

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

    /// <summary>A rule half written.</summary>
    public bool IsHoldingWork => _editor is { HasChanges: true };

    internal RuleEditor? Editor => _editor;

    private void Follow(bool on)
    {
        if (on == _following) return;
        _following = on;

        if (on)
        {
            _module.Changed += Show;
            if (_module.Others is { } others) others.StateChanged += OnModule;
            LookAtPaths();
            Show();
        }
        else
        {
            _module.Changed -= Show;
            if (_module.Others is { } others) others.StateChanged -= OnModule;
            _deleting = null;
        }
    }

    /// <summary>Another module was switched on or off, and a rule may need it.</summary>
    private void OnModule(IModule module) => Show();

    private void LookAtPaths()
    {
        foreach (var path in _module.Store.Rules.SelectMany(r => r.Do).Where(s => s.Do == StepKind.Open).Select(s => s.Path).Distinct())
        {
            _module.Opener.Look(path, problem =>
            {
                if (_paths.TryGetValue(path, out var before) && before == problem) return;
                _paths[path] = problem;
                if (_following) Show();
            });
        }
    }

    // ---- the list ----

    private void Show()
    {
        var focused = (Keyboard.FocusedElement as FrameworkElement)?.Tag as string;
        var store = _module.Store;

        _off.Visibility = _module.Engine is null ? Visibility.Visible : Visibility.Collapsed;
        Look.Say(_trouble, store.SaveFailed
            ? "Islet could not save this. What you see works until Islet is closed, and not after."
            : store.Trouble);

        _rows.Children.Clear();
        if (store.Rules.Count == 0) _rows.Children.Add(Look.Hint("None yet. Write one, or add one of the ready-made ones below."));
        foreach (var rule in store.Rules) _rows.Children.Add(Row(rule));

        // Every row has just been built again. Whoever pressed a button with the keyboard stays
        // on it, or goes to the first button if it has gone.
        if (focused is not null && _editor is null) (Find(_list, focused) ?? Find(_list, "new"))?.Focus();
    }

    private Border Row(Rule rule)
    {
        var name = Wording.NameOf(rule);
        var standing = Standing.Of(_module, rule, _paths);

        var on = new CheckBox
        {
            Style = Look.Find("Switch"),
            IsChecked = rule.On,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, Space.Md, 0),
            Tag = $"switch {rule.Id}",
        };
        AutomationProperties.SetName(on, name);
        AutomationProperties.SetHelpText(on, $"{Wording.Sentence(rule)} {standing.Text}");

        // Checked and Unchecked, never Click, which a screen reader does not raise. After the
        // event, because this builds the row again.
        on.Checked += (_, _) => Dispatcher.BeginInvoke(() => _module.Switch(rule, true));
        on.Unchecked += (_, _) => Dispatcher.BeginInvoke(() => _module.Switch(rule, false));

        var words = new StackPanel();
        if (rule.Name.Length > 0) words.Children.Add(new TextBlock { Text = rule.Name, Style = Look.Find("SubHeading"), TextWrapping = TextWrapping.Wrap });
        words.Children.Add(Look.Text(Wording.Sentence(rule)));

        var status = Look.Text(standing.Text, standing.Is == Standing.Kind.Fine ? "Muted" : "Warn", TypeScale.Caption);
        status.Margin = new Thickness(0, Space.Xs, 0, Space.Sm);
        words.Children.Add(status);

        var buttons = new WrapPanel();
        if (standing.Is == Standing.Kind.ToAllow)
            Button("Allow on this PC", "allow", () => { _module.Allow(rule); News($"{name} is allowed on this PC."); }, primary: true);
        if (standing.Is == Standing.Kind.Stopped)
            Button("Start it again", "again", () => { _module.StartAgain(rule); News($"{name} is started again."); }, primary: true);

        var attempt = Button("Try it now", "try", () => Try(rule));
        attempt.IsEnabled = _module.Engine is not null && standing.Is != Standing.Kind.ToAllow;
        Button("Edit", "edit", () => Edit(rule));

        var sure = _deleting == rule.Id;
        Button(sure ? "Delete for good" : "Delete", "delete", () => Delete(rule));
        if (sure) Button("Keep", "keep", () => { _deleting = null; Show(); });
        words.Children.Add(buttons);

        var row = new DockPanel();
        DockPanel.SetDock(on, Dock.Left);
        row.Children.Add(on);
        row.Children.Add(words);

        var border = new Border { Child = row, Padding = new Thickness(0, Space.Md, 0, Space.Sm), BorderThickness = new Thickness(0, 1, 0, 0) };
        border.SetResourceReference(Border.BorderBrushProperty, "Line");
        border.Margin = new Thickness(0, Space.Md, 0, 0);
        return border;

        Button Button(string label, string what, Action click, bool primary = false)
        {
            var button = Look.Button(label, $"{label}: {name}", click, primary);
            button.Tag = $"{what} {rule.Id}";
            button.Margin = new Thickness(0, 0, Space.Sm, Space.Xs);
            buttons.Children.Add(button);
            return button;
        }
    }

    private DockPanel ExampleRow(Rule example)
    {
        var add = Look.Button("Add", $"Add {example.Name}", () =>
        {
            if (_module.Store.Rules.Count >= Rule.MostRules)
            {
                News($"There are {Rule.MostRules} rules already, which is as many as there can be.");
                return;
            }

            _module.Put(example with { Id = Guid.NewGuid(), On = false });
            News($"{example.Name} is added to your rules, switched off.");
        });
        add.Margin = new Thickness(Space.Md, 0, 0, 0);

        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = example.Name, Style = Look.Find("SubHeading") });
        words.Children.Add(Look.Text(Wording.Sentence(example), "InkSoft"));

        var row = new DockPanel { Margin = new Thickness(0, Space.Md, 0, 0) };
        DockPanel.SetDock(add, Dock.Right);
        row.Children.Add(add);
        row.Children.Add(words);
        return row;
    }

    private void News(string text) => Look.Say(_news, text);

    private void Try(Rule rule)
    {
        if (_module.Engine is not { } engine) return;
        engine.RunByHand(rule, window: null);
        Show();
        News($"{Wording.NameOf(rule)}: {Standing.Of(_module, rule, _paths).Text}");
    }

    private void Delete(Rule rule)
    {
        if (_deleting != rule.Id)
        {
            _deleting = rule.Id;
            News($"Press again to delete {Wording.NameOf(rule)}. It cannot be brought back.");
            Show();
            return;
        }

        _deleting = null;
        _module.Remove(rule);
        News($"{Wording.NameOf(rule)} is deleted.");
    }

    // ---- writing one ----

    internal void Edit(Rule? rule)
    {
        if (rule is null && _module.Store.Rules.Count >= Rule.MostRules)
        {
            News($"There are {Rule.MostRules} rules already, which is as many as there can be.");
            return;
        }

        _deleting = null;
        _editor = new RuleEditor(_module, rule, saved => Close(rule, saved));
        _editing.Content = _editor;
        _list.Visibility = Visibility.Collapsed;
        _scroll.ScrollToTop();
        _editor.Begin();
    }

    private void Close(Rule? before, Rule? saved)
    {
        _editor = null;
        _editing.Content = null;
        _list.Visibility = Visibility.Visible;

        if (saved is not null)
        {
            _module.Put(saved);
            LookAtPaths();
            News($"{Wording.NameOf(saved)} is saved{(saved.On ? "" : ", switched off")}.");
        }

        Show();

        // To the rule that was being written, once the list is on the screen again.
        var there = (saved ?? before) is { } rule ? $"edit {rule.Id}" : "new";
        Dispatcher.BeginInvoke(() => (Find(_list, there) ?? Find(_list, "new"))?.Focus());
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
