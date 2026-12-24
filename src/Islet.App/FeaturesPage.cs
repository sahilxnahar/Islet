// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Islet.Core;
using Islet.Shared;

namespace Islet.App;

/// <summary>
/// Every module as a card with a switch, and the setups above them.
///
/// Made from the modules that are registered, with their own names and their own words, so
/// one that is added to Islet is on this page without this page being touched.
/// </summary>
internal sealed class FeaturesPage : UserControl
{
    private sealed record Card(IModule Module, ModuleGroup Group, Grid Face, CheckBox Switch, TextBlock State);

    // What the filter is set to: one of these, or the id of a group.
    private const string Everything = "all";
    private const string OnOnly = "on";

    /// <summary>How many cards are made before the page is shown: more than fit in the window as it opens.</summary>
    private const int AtOnce = 12;

    private readonly Settings _settings;
    private readonly ModuleHost _host;
    private readonly Action<string> _open;
    private readonly CardGrid _grid = new();
    private readonly List<Card> _cards = [];
    private readonly Queue<IModule> _waiting;
    private readonly TextBlock _count = Look.Hint("");
    private readonly TextBlock _nothing = Look.Hint(Tr("No feature matches that."));
    private readonly SetupPicker _setups;
    private readonly Button _use;
    private readonly Button _undo;
    private readonly TextBlock _done = Look.Text("");

    private string _group = Everything;
    private string _query = string.Empty;
    private bool _following;

    public FeaturesPage(Settings settings, ModuleHost host, Action<string> open)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(open);
        _settings = settings;
        _host = host;
        _open = open;

        var page = new StackPanel();

        // ------------------------------------------------- setups
        _setups = new SetupPicker(settings, host.Modules);
        _use = Look.Button(Tr("Switch these on"), null, UseSetup, primary: true);
        _undo = Look.Button(Tr("Undo"), null, UndoSetup);
        _done.Visibility = Visibility.Collapsed;
        _done.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetLiveSetting(_done, AutomationLiveSetting.Polite);

        var setups = Look.Card(page, Tr("ONE-CLICK SETUPS"));
        var about = Look.Hint(Tr("Pick one to see what it would switch on. Nothing is ever switched off, and it can be undone."));
        about.Margin = new Thickness(0, 0, 0, 8);
        setups.Children.Insert(1, about);
        setups.Children.Add(_setups);
        foreach (var button in (Button[])[_use, _undo]) button.Margin = new Thickness(0, 12, 10, 0);
        _done.Margin = new Thickness(0, 12, 0, 0);
        setups.Children.Add(new DockPanel { Children = { _use, _undo, _done } });
        _setups.Changed += ShowSetup;

        // ------------------------------------------------- filter
        var groups = new WrapPanel { Margin = new Thickness(-3, 0, 0, 0) };
        AutomationProperties.SetName(groups, Tr("Show"));
        var name = "features-" + Guid.NewGuid().ToString("N");
        foreach (var (id, words) in (IEnumerable<(string, string)>)[(Everything, Tr("All")), (OnOnly, Tr("Switched on")), .. GroupsHere().Select(g => (g.Id, g.Name))])
        {
            var choice = new RadioButton { Content = words, GroupName = name, IsChecked = id == Everything, Style = Look.Find("Choice") };
            choice.Checked += (_, _) => { _group = id; Show(); };
            groups.Children.Add(choice);
        }

        page.Children.Add(groups);
        _count.Margin = new Thickness(2, 10, 0, 10);
        AutomationProperties.SetLiveSetting(_count, AutomationLiveSetting.Polite);
        page.Children.Add(_count);
        page.Children.Add(_grid);
        _nothing.Visibility = Visibility.Collapsed;
        page.Children.Add(_nothing);

        // ------------------------------------------------- cards
        _waiting = new Queue<IModule>(
            ModuleCatalogue.Groups.SelectMany(g => host.Modules.Where(m => ModuleCatalogue.GroupOf(m.Id) == g)));
        MakeCards(AtOnce);
        if (_waiting.Count > 0) Dispatcher.BeginInvoke(DispatcherPriority.Background, MakeTheRest);

        Content = new ScrollViewer
        {
            Focusable = false,
            Content = ModulePage.Column(page, 1280),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 12, 0),
        };

        ShowSetup();
        Show();

        Loaded += (_, _) =>
        {
            host.StateChanged -= OnStateChanged;
            host.StateChanged += OnStateChanged;

            // Anything may have been switched while the page was put away.
            FollowAll();
        };
        Unloaded += (_, _) => host.StateChanged -= OnStateChanged;
    }

    private IEnumerable<ModuleGroup> GroupsHere() =>
        ModuleCatalogue.Groups.Where(g => _host.Modules.Any(m => ModuleCatalogue.GroupOf(m.Id) == g));

    // ---------------------------------------------------------------- cards

    private void MakeCards(int howMany)
    {
        for (; howMany > 0 && _waiting.TryDequeue(out var module); howMany--)
        {
            var card = MakeCard(module);
            _cards.Add(card);
            _grid.Children.Add(card.Face);
        }
    }

    /// <summary>A few at a time, so that a click in between is answered at once.</summary>
    private void MakeTheRest()
    {
        MakeCards(6);
        Show();
        if (_waiting.Count > 0) Dispatcher.BeginInvoke(DispatcherPriority.Background, MakeTheRest);
    }

    /// <summary>
    /// The card is a button that opens the module's page. The switch lies on top of it and
    /// not inside: a control inside a button is not something a screen reader can reach,
    /// and pressing the switch would have pressed the card.
    /// </summary>
    private Card MakeCard(IModule module)
    {
        var group = ModuleCatalogue.GroupOf(module.Id);
        var sentence = ModuleCatalogue.Sentence(module);

        var glyph = new TextBlock
        {
            Text = ModuleCatalogue.GlyphOf(module),
            FontFamily = Glyphs,
            FontSize = 18,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
        };
        glyph.SetResourceReference(TextBlock.ForegroundProperty, "Accent");

        var name = Look.Text(module.Name);
        name.FontWeight = FontWeights.SemiBold;

        // Room for the switch, which is laid over this corner.
        var top = new DockPanel { Margin = new Thickness(0, 0, 52, 8), MinHeight = 22 };
        DockPanel.SetDock(glyph, Dock.Left);
        name.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(glyph);
        top.Children.Add(name);

        var words = Look.Hint(module.IsAvailable ? sentence : module.UnavailableReason ?? Tr("This machine cannot run it."));
        words.Margin = new Thickness(0);

        var where = Look.Text(group.Name, "Dimmer", TypeScale.Caption);
        var state = Look.Text("", "Dimmer", TypeScale.Caption);
        state.HorizontalAlignment = HorizontalAlignment.Right;
        var foot = new Grid { Margin = new Thickness(0, 10, 0, 0), VerticalAlignment = VerticalAlignment.Bottom, Children = { where, state } };

        var inside = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        inside.Children.Add(top);
        inside.Children.Add(foot);
        inside.Children.Add(words);

        var open = new Button { Style = Look.Find("FeatureCard"), Content = inside };
        AutomationProperties.SetName(open, Tr($"{module.Name}, open its page"));
        AutomationProperties.SetHelpText(open, sentence);
        open.Click += (_, _) => _open(module.Id);

        var toggle = new CheckBox
        {
            Style = Look.Find("Switch"),
            IsEnabled = module.IsAvailable,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 17, 17, 0),
        };
        AutomationProperties.SetName(toggle, Tr($"Turn {module.Name} on or off"));
        AutomationProperties.SetHelpText(toggle, sentence);

        var card = new Card(module, group, new Grid { Children = { open, toggle } }, toggle, state);
        Follow(card);
        toggle.Checked += (_, _) => Turn(card, on: true);
        toggle.Unchecked += (_, _) => Turn(card, on: false);
        return card;
    }

    private static readonly System.Windows.Media.FontFamily Glyphs = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private void Turn(Card card, bool on)
    {
        if (_following) return;
        ModulePage.Turn(_settings, _host, card.Module, on);
        Follow(card);
    }

    /// <summary>
    /// Not at once: when Islet closes, every module stops in turn, and there is no use in
    /// drawing each of them. Work left for the dispatcher is not reached then.
    /// </summary>
    private void OnStateChanged(IModule module)
    {
        if (_changed.Count == 0) Dispatcher.BeginInvoke(FollowAll);
        _changed.Add(module.Id);
    }

    private readonly HashSet<string> _changed = [];

    private void FollowAll()
    {
        _changed.Clear();
        foreach (var card in _cards) Follow(card);
        _setups.Refresh();
        Show();
    }

    private void Follow(Card card)
    {
        var state = _host.StateOf(card.Module.Id);
        _following = true;
        card.Switch.IsChecked = state is ModuleState.Running or ModuleState.Failed;
        _following = false;

        // The switch says on and off. Words only for what it cannot say.
        card.State.Text = state switch
        {
            ModuleState.Failed => Tr("Did not start"),
            ModuleState.Unavailable => Tr("Not on this computer"),
            _ => "",
        };
        card.State.SetResourceReference(TextBlock.ForegroundProperty, state == ModuleState.Failed ? "Bad" : "Dimmer");
    }

    // --------------------------------------------------------------- filter

    /// <summary>What is typed in the search box over the sidebar.</summary>
    internal void Search(string query)
    {
        _query = query;
        Show();
    }

    private void Show()
    {
        // Searching for a card that has not been made yet has to find it.
        if (_group != Everything || !string.IsNullOrWhiteSpace(_query)) MakeCards(int.MaxValue);

        var shown = 0;
        foreach (var card in _cards)
        {
            var keep = (_group == Everything
                        || (_group == OnOnly ? card.Switch.IsChecked == true : card.Group.Id == _group))
                       && PageSearch.Matches(_query, card.Module.Name, card.Module.Description, ModuleCatalogue.KeywordsFor(card.Module.Id));
            card.Face.Visibility = keep ? Visibility.Visible : Visibility.Collapsed;
            if (keep) shown++;
        }

        shown += _waiting.Count;
        var on = _host.Modules.Count(m => _host.IsRunning(m.Id));
        var all = _host.Modules.Count;
        var words = shown == all
            ? Plural(all, $"{all} feature, {on} on. Select it to open its page.", $"{all} features, {on} on. Select one to open its page.")
            : Plural(all, $"{shown} of {all} feature.", $"{shown} of {all} features.");
        if (_count.Text != words) _count.Text = words;
        _nothing.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // --------------------------------------------------------------- setups

    private void ShowSetup()
    {
        var count = _setups.Plan?.WillSwitchOn.Count ?? 0;
        _use.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _use.Content = Plural(count, "Switch it on", $"Switch on all {count}");
        AutomationProperties.SetName(_use, _setups.Plan is { } plan ? Tr($"Switch on {SetupPlan.Names(plan.WillSwitchOn)}") : Tr("Switch these on"));

        var last = Setups.Last;
        _undo.Visibility = last is not null && last.Modules.Any() ? Visibility.Visible : Visibility.Collapsed;
        if (last is null) return;

        _undo.Content = Tr($"Undo {last.Setup.Name}");
        AutomationProperties.SetName(_undo, Tr($"Undo {last.Setup.Name}: switch off {SetupPlan.Names(last.Modules)}"));
    }

    private async void UseSetup()
    {
        if (_setups.Plan is not { WillSwitchOn.Count: > 0 } plan) return;

        _use.IsEnabled = _undo.IsEnabled = false;
        var run = new SetupRun(plan, _settings);
        foreach (var module in run.Start(_host))
        {
            _done.Visibility = Visibility.Visible;
            _done.Text = Tr($"{module.Name} is on.");
            await Dispatcher.Yield(DispatcherPriority.Background);
        }

        var failed = run.Modules.Where(m => _host.StateOf(m.Id) == ModuleState.Failed).ToList();
        _use.IsEnabled = _undo.IsEnabled = true;
        FollowAll();
        Look.Say(_done, failed.Count == 0
            ? Tr($"Switched on {SetupPlan.Names(run.Modules)}.")
            : Tr($"{SetupPlan.Names(failed)} did not start. The log says why."));
    }

    private void UndoSetup()
    {
        if (Setups.Last is not { } run) return;

        var names = SetupPlan.Names(run.Modules);
        run.Undo(_host);
        FollowAll();
        Look.Say(_done, Tr($"Switched off {names} again."));
    }
}
