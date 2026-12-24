// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Automations;

/// <summary>One line of the list of commands.</summary>
/// <param name="Title">What the rule will remember. For a pair, one of the two.</param>
internal sealed record CommandChoice(string Module, string ModuleName, string Id, string Title, string About, string Words)
{
    internal Step ToStep() => new() { Do = StepKind.Command, Module = Module, ModuleName = ModuleName, Command = Id, Title = Title };

    /// <summary>What there is to choose, and the titles of what was left out because Islet asks first.</summary>
    internal static (List<CommandChoice> Choices, List<string> Asks) From(IEnumerable<Offer> offers)
    {
        var choices = new List<CommandChoice>();
        var asks = new List<string>();

        foreach (var (module, command) in offers)
        {
            if (command.Confirm is not null)
            {
                asks.Add(command.Title);
                continue;
            }

            // Both of a pair, whichever would do something at this moment.
            var known = KnownCommands.Ways.TryGetValue(command.Id, out var ways) && ways.Contains(command.Title);
            foreach (var title in known ? ways! : [command.Title])
            {
                var about = title == command.Title && command.Subtitle.Length > 0 ? $"{module.Name}. {command.Subtitle}" : module.Name;
                if (KnownCommands.ActsOnAWindow(command.Id)) about = $"{module.Name}. Acts on one window: the app’s, in a rule about an app, and otherwise the one in front";
                choices.Add(new CommandChoice(module.Id, module.Name, command.Id, title, about, $"{title} {module.Name} {command.Keywords}"));
            }
        }

        return (choices, asks);
    }

    /// <summary>Every word typed has to be in there somewhere.</summary>
    internal bool Matches(string typed) =>
        typed.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => Words.Contains(w, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>A match in the title before one in the other words.</summary>
    internal int Rank(string typed) =>
        typed.Length == 0 || Title.Contains(typed, StringComparison.CurrentCultureIgnoreCase) ? 0 : 1;
}

/// <summary>
/// Finds one of Islet's commands by typing part of it. All of it can be reached from the
/// keyboard: type, arrow down, Enter. Escape goes back.
/// </summary>
internal sealed class CommandPicker : UserControl
{
    private readonly List<CommandChoice> _choices;
    private readonly TextBox _typed = Look.Field("Search what Islet can do", 360, 60);
    private readonly TextBlock _count = Look.Hint("");
    private readonly ListBox _list = new() { MaxHeight = 320, BorderThickness = new Thickness(1), Background = Brushes.Transparent, Margin = new Thickness(0, Space.Sm, 0, 0) };
    private readonly Action<CommandChoice?> _done;

    internal CommandPicker(OtherModules? others, Action<CommandChoice?> done)
    {
        _done = done;
        (_choices, var asks) = CommandChoice.From(others?.All() ?? []);

        _list.SetResourceReference(BorderBrushProperty, "LineHi");
        _list.SetResourceReference(ForegroundProperty, "Ink");
        AutomationProperties.SetName(_list, "What Islet can do");
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);

        var root = new StackPanel();
        var page = Look.Card(root, "SOMETHING ISLET CAN DO");
        page.Children.Add(Look.Labelled("Type part of what it should do", _typed));
        page.Children.Add(_count);
        page.Children.Add(_list);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, Space.Md, 0, 0) };
        buttons.Children.Add(Look.Button("Use this", "Use the chosen command", Choose, primary: true));
        buttons.Children.Add(Look.Button("Back", "Back to the rule", () => _done(null)));
        page.Children.Add(buttons);

        if (others?.SwitchedOff() is { Count: > 0 } off)
            page.Children.Add(Look.Hint($"More can be chosen from features that are switched off now: {Wording.Join(off)}."));
        if (asks.Count > 0)
        {
            page.Children.Add(Look.Hint($"Not in this list, because Islet asks before doing them and nobody may be there to answer: {Wording.Join(asks)}."));
        }

        Content = root;
        _typed.TextChanged += (_, _) => Fill();
        _typed.PreviewKeyDown += OnTypedKey;
        _list.PreviewKeyDown += OnListKey;
        _list.MouseDoubleClick += (_, _) => Choose();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            _done(null);
        };
        Fill();
    }

    internal TextBox Typed => _typed;

    internal IReadOnlyList<CommandChoice> Shown => [.. _list.Items.OfType<ListBoxItem>().Select(i => (CommandChoice)i.Tag)];

    internal void Begin() => Dispatcher.BeginInvoke(() => _typed.Focus());

    private void Fill()
    {
        var typed = _typed.Text.Trim();
        _list.Items.Clear();
        foreach (var choice in _choices.Where(c => c.Matches(typed)).OrderBy(c => c.Rank(typed)))
        {
            var words = new StackPanel { Margin = new Thickness(2, Space.Xs, 2, Space.Xs) };
            words.Children.Add(Look.Text(choice.Title));
            words.Children.Add(Look.Text(choice.About, "Muted", TypeScale.Caption));

            var item = new ListBoxItem { Content = words, Tag = choice, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(item, $"{choice.Title}. {choice.About}");
            _list.Items.Add(item);
        }

        _list.SelectedIndex = _list.Items.Count > 0 ? 0 : -1;
        if (_list.Items.Count > 0) _list.ScrollIntoView(_list.Items[0]);
        Look.Say(_count, _choices.Count == 0 ? "Nothing in Islet offers a command right now. Switch on the features you want to use here."
            : _list.Items.Count == 0 ? "Nothing matches that."
            : $"{Wording.Count(_list.Items.Count, "command")}.");
    }

    private void OnTypedKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Choose();
        }
        else if (e.Key == Key.Down && _list.Items.Count > 0)
        {
            e.Handled = true;
            ((ListBoxItem)(_list.SelectedItem ?? _list.Items[0])).Focus();
        }
    }

    private void OnListKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Choose();
        }
        else if (e.Key == Key.Up && _list.SelectedIndex <= 0)
        {
            e.Handled = true;
            _typed.Focus();
        }
    }

    internal void Choose()
    {
        if (_list.SelectedItem is ListBoxItem { Tag: CommandChoice choice }) _done(choice);
    }
}
