// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Islet.Modules.Timers;

namespace Islet.Modules.Usage;

/// <summary>A name, a length of time and a bar. One colour: the length is the whole message.</summary>
internal class BarRow : StackPanel
{
    private readonly TextBlock _name = Look.Text("");
    private readonly TextBlock _time = Look.Text("", "InkSoft");
    private readonly ColumnDefinition _filled = new();
    private readonly ColumnDefinition _rest = new();
    private readonly Border _bar = new() { Height = 8, CornerRadius = new CornerRadius(0, 4, 4, 0), MinWidth = 3 };

    internal BarRow(UIElement? after = null)
    {
        Margin = new Thickness(0, Space.Md, 0, 0);

        _name.TextWrapping = TextWrapping.NoWrap;
        _name.TextTrimming = TextTrimming.CharacterEllipsis;
        _time.Margin = new Thickness(Space.Md, 0, 0, 0);
        Grid.SetColumn(_time, 1);

        var line = new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.Children.Add(_name);
        line.Children.Add(_time);

        _bar.SetResourceReference(Border.BackgroundProperty, "Accent");
        var track = new Grid { Margin = new Thickness(0, Space.Xs, 0, 0) };
        track.ColumnDefinitions.Add(_filled);
        track.ColumnDefinitions.Add(_rest);
        track.Children.Add(_bar);

        var text = new StackPanel { Background = System.Windows.Media.Brushes.Transparent };
        text.Children.Add(line);
        text.Children.Add(track);
        Text = text;

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(text);
        if (after is not null)
        {
            Grid.SetColumn(after, 1);
            row.Children.Add(after);
        }

        Children.Add(row);
    }

    protected StackPanel Text { get; }

    /// <param name="share">Of the longest, from nought to one.</param>
    internal void Show(string name, TimeSpan time, double share, string tip)
    {
        _name.Text = name;
        _time.Text = Wording.Length(time);
        _filled.Width = new GridLength(share, GridUnitType.Star);
        _rest.Width = new GridLength(1 - share, GridUnitType.Star);
        _bar.Visibility = time > TimeSpan.Zero ? Visibility.Visible : Visibility.Hidden;
        Text.ToolTip = tip;
    }
}

/// <summary>A program, with what can be done about it folded away underneath.</summary>
internal sealed class ProgramRow : BarRow
{
    private static readonly int[] LimitChoices = [15, 30, 45, 60, 90, 120, 180, 240, 360];

    private readonly UsageModule _module;
    private readonly string _key;
    private readonly TextBlock _limit = Look.Text("", "Muted", TypeScale.Caption);
    private readonly StackPanel _more = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, Space.Md) };
    private string _name = "";

    private ProgramRow(UsageModule module, string key, Button options)
        : base(options)
    {
        _module = module;
        _key = key;
        Options = options;
        options.Margin = new Thickness(Space.Lg, 0, 0, 0);
        options.Click += (_, _) => Unfold(_more.Visibility != Visibility.Visible);
        _limit.Margin = new Thickness(0, Space.Xs, 0, 0);
        Text.Children.Add(_limit);
        Children.Add(_more);
    }

    internal ProgramRow(UsageModule module, string key)
        : this(module, key, Look.Button("Options", null, static () => { }))
    {
    }

    internal Button Options { get; }

    internal void Show(ProgramTime entry, TimeSpan longest, TimeSpan total, bool isToday)
    {
        _name = entry.Name;
        AutomationProperties.SetName(Options, $"Options for {_name}");

        var share = total > TimeSpan.Zero ? entry.Time / total : 0;
        base.Show(_name, entry.Time, longest > TimeSpan.Zero ? entry.Time / longest : 0,
            $"{_name}: {Wording.Exact(entry.Time)}, {share.ToString("P0", CultureInfo.CurrentCulture)} of the time shown. Its file is {_key}.");

        if (isToday && _module.Choices?.Limits.TryGetValue(_key, out var minutes) is true)
        {
            var over = entry.Time - TimeSpan.FromMinutes(minutes);
            var limit = Wording.Length(TimeSpan.FromMinutes(minutes));
            _limit.Text = over >= TimeSpan.FromMinutes(1) ? $"{Wording.Length(over)} over your limit of {limit}"
                : over >= TimeSpan.Zero ? $"Your limit of {limit} is reached"
                : $"{Wording.Length(-over)} left of {limit}";
            _limit.SetResourceReference(TextBlock.ForegroundProperty, over >= TimeSpan.Zero ? "Warn" : "Muted");
            _limit.Visibility = Visibility.Visible;
        }
        else
        {
            _limit.Visibility = Visibility.Collapsed;
        }
    }

    private void Unfold(bool on)
    {
        _more.Children.Clear();
        _more.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) return;

        // A limit from another list of choices joins this one, so that looking changes nothing.
        var now = _module.Choices?.Limits.TryGetValue(_key, out var minutes) is true ? minutes : 0;
        var choice = Look.Choice($"Daily limit for {_name}", LimitChoices.Append(0).Append(now).Distinct().Order(), now,
            static m => m == 0 ? "No limit" : Wording.Length(TimeSpan.FromMinutes(m)),
            m => _module.Limit(_key, m == 0 ? null : m));
        _more.Children.Add(Look.Labelled("Daily limit", choice));
        _more.Children.Add(Look.Hint("A notice says when it is reached. Nothing is closed or blocked."));

        var confirm = new Confirm("Leave out…", $"Leave out {_name}",
            $"{_name} is no longer counted, and what is recorded for it is deleted from every day. This cannot be undone.",
            "Leave it out and delete", () => _module.LeaveOut(new ProgramId(_key, _name)));
        _more.Children.Add(confirm);
    }
}

/// <summary>A button that asks again before it does something there is no way back from.</summary>
internal sealed class Confirm : StackPanel
{
    internal Confirm(string label, string spoken, string question, string yes, Action act)
    {
        Margin = new Thickness(0, Space.Md, 0, 0);

        var ask = new StackPanel { Visibility = Visibility.Collapsed };
        Button first = null!;
        var sure = Look.Button(yes, null, () =>
        {
            Fold(false);
            act();
        }, primary: true);
        var cancel = Look.Button("Cancel", null, () =>
        {
            Fold(false);
            first.Focus();
        });
        first = Look.Button(label, spoken, () =>
        {
            Fold(true);

            // On the harmless one, so that pressing Enter twice deletes nothing.
            cancel.Focus();
        });
        first.HorizontalAlignment = HorizontalAlignment.Left;

        var says = Look.Text(question, "InkSoft");
        AutomationProperties.SetHelpText(sure, question);
        AutomationProperties.SetHelpText(cancel, question);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, Space.Sm, 0, 0) };
        buttons.Children.Add(sure);
        buttons.Children.Add(cancel);
        ask.Children.Add(says);
        ask.Children.Add(buttons);

        Children.Add(first);
        Children.Add(ask);

        void Fold(bool open)
        {
            ask.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            first.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
