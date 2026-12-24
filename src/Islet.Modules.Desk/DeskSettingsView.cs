// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.Desk;

/// <summary>
/// The module's page: a card for each feature, its switch first.
///
/// Written in code because the corner card is the same row four times. Saved the moment
/// anything changes, like every other page in the suite.
/// </summary>
internal sealed class DeskSettingsView : UserControl
{
    private readonly DeskModule _module;
    private readonly DeskOptions _options;

    internal DeskSettingsView(DeskModule module)
    {
        _module = module;
        _options = module.Options;

        var root = new StackPanel();
        root.Children.Add(CornerCard());
        root.Children.Add(TrayCard());
        root.Children.Add(TopCard());
        Content = root;

        // Listening only while somebody can see it, or every visit to the page would leave
        // another listener behind.
        Loaded += (_, _) => { Follow(_module.Tray); FollowTop(_module.Top); };
        Unloaded += (_, _) => { Follow(null); FollowTop(null); };
    }

    private Border CornerCard()
    {
        var panel = Card("HOT CORNERS");
        var rows = new StackPanel { IsEnabled = _options.HotCorners };

        panel.Children.Add(Switch("Do something when the pointer is pushed into a corner", _options.HotCorners, on =>
        {
            _options.HotCorners = on;
            rows.IsEnabled = on;
            _module.Save();
        }));

        panel.Children.Add(Hint(
            "Corners are ignored while a full-screen program or game is in front, and while " +
            "a mouse button is held, so dragging a window into one does nothing extra."));

        rows.Children.Add(CornerRow("Top left", _options.TopLeft));
        rows.Children.Add(CornerRow("Top right", _options.TopRight));
        rows.Children.Add(CornerRow("Bottom left", _options.BottomLeft));
        rows.Children.Add(CornerRow("Bottom right", _options.BottomRight));
        panel.Children.Add(rows);

        panel.Children.Add(Hint(
            "With several screens, only corners the pointer cannot slide past count. Turning " +
            "the display off waits until the pointer is still, because any movement turns it " +
            "back on; on many laptops the machine also goes to sleep a moment later, the same " +
            "as when the display times out."));

        return new Border { Style = Find("Card"), Child = panel };
    }

    private Grid CornerRow(string name, CornerSetting setting)
    {
        var grid = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });

        var label = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(label);

        Put(1, Choice($"{name} corner: what it does",
            [
                CornerAction.Nothing, CornerAction.ShowDesktop, CornerAction.TaskView,
                CornerAction.NotificationCentre, CornerAction.Lock, CornerAction.DisplayOff,
            ],
            setting.Action, DeskActions.Describe, value => setting.Action = value));

        Put(2, Choice($"{name} corner: how long the pointer has to stay",
            WithCurrent([0, 150, 250, 500, 1000], setting.DwellMs), setting.DwellMs, Wait,
            value => setting.DwellMs = value));

        Put(3, Choice($"{name} corner: key to hold",
            [CornerKey.None, CornerKey.Ctrl, CornerKey.Shift, CornerKey.Alt],
            setting.Key, key => key == CornerKey.None ? "No key" : $"With {key}", value => setting.Key = value));

        return grid;

        void Put(int column, ComboBox box)
        {
            box.Margin = new Thickness(column == 1 ? 0 : 8, 0, 0, 0);
            Grid.SetColumn(box, column);
            grid.Children.Add(box);
        }
    }

    // ---- hiding windows ----

    private readonly StackPanel _hidden = new();
    private readonly TextBlock _shortcut = Hint("");
    private TrayWindows? _followed;

    private Border TrayCard()
    {
        var panel = Card("HIDE A WINDOW IN THE TRAY");

        panel.Children.Add(Switch("Hide the active window with a shortcut", _options.HideToTray, on =>
        {
            _options.HideToTray = on;
            _module.Save();
            Follow(_module.Tray);
        }));

        panel.Children.Add(_shortcut);
        panel.Children.Add(Hint(
            "The window keeps running and gets an icon in the tray; select the icon to bring it " +
            "back. Windows often puts new icons behind the small arrow next to the clock. Every " +
            "hidden window comes back when you switch this off or close Islet, and the next time " +
            "Islet starts if it was stopped suddenly."));
        panel.Children.Add(Hint(
            "Not every window can be hidden. Programs running as administrator, dialogs, and " +
            "parts of Windows itself are left alone, and Islet says why."));
        panel.Children.Add(_hidden);

        ShowHidden();
        return new Border { Style = Find("Card"), Child = panel };
    }

    private void Follow(TrayWindows? tray)
    {
        if (_followed is not null) _followed.Changed -= OnHiddenChanged;
        _followed = tray;
        if (_followed is not null) _followed.Changed += OnHiddenChanged;
        ShowHidden();
    }

    private void OnHiddenChanged(object? sender, EventArgs e) => ShowHidden();

    private void ShowHidden()
    {
        _shortcut.Text = DescribeShortcut(DeskModule.HideShortcutId, DeskModule.DefaultHideShortcut);
        _hidden.Children.Clear();

        if (_module.Tray is not { } tray) return;

        foreach (var (id, title) in tray.Hidden) _hidden.Children.Add(WindowRow(title, "Bring back", () => tray.Show(id)));
    }

    private static DockPanel WindowRow(string title, string action, Action run)
    {
        var button = new Button
        {
            Content = action,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(12, 0, 0, 0),
        };

        AutomationProperties.SetName(button, $"{action} {title}");
        button.Click += (_, _) => run();
        DockPanel.SetDock(button, Dock.Right);

        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        row.Children.Add(button);
        row.Children.Add(new TextBlock
        {
            Text = title,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        return row;
    }

    // ---- keeping windows on top ----

    private readonly StackPanel _onTop = new();
    private readonly TextBlock _topShortcut = Hint("");
    private TopWindows? _followedTop;

    private Border TopCard()
    {
        var panel = Card("KEEP A WINDOW ON TOP");
        var edge = Switch("Give it a coloured edge", _options.KeepOnTopEdge, on =>
        {
            _options.KeepOnTopEdge = on;
            _module.Save();
        });
        edge.IsEnabled = _options.KeepOnTop;
        edge.Margin = new Thickness(0, 10, 0, 0);

        panel.Children.Add(Switch("Keep the active window on top with a shortcut", _options.KeepOnTop, on =>
        {
            _options.KeepOnTop = on;
            edge.IsEnabled = on;
            _module.Save();
            FollowTop(_module.Top);
        }));

        panel.Children.Add(_topShortcut);
        panel.Children.Add(Hint(
            "Press it again to stop. A video, a call or a set of notes stays in view while you " +
            "work in something else. Every window goes back among the others when you switch " +
            "this off or close Islet."));

        // Windows 10 cannot colour an edge, and a switch that does nothing is worse than none.
        if (WindowsVersion.IsWin11) panel.Children.Add(edge);

        panel.Children.Add(Hint(
            "Programs running as administrator and parts of Windows itself are left alone, and " +
            "so is a window that keeps itself on top already."));
        panel.Children.Add(_onTop);

        ShowOnTop();
        return new Border { Style = Find("Card"), Child = panel };
    }

    private void FollowTop(TopWindows? top)
    {
        if (_followedTop is not null) _followedTop.Changed -= OnTopChanged;
        _followedTop = top;
        if (_followedTop is not null) _followedTop.Changed += OnTopChanged;
        ShowOnTop();
    }

    private void OnTopChanged(object? sender, EventArgs e) => ShowOnTop();

    private void ShowOnTop()
    {
        _topShortcut.Text = DescribeShortcut(DeskModule.TopShortcutId, DeskModule.DefaultTopShortcut);
        _onTop.Children.Clear();

        if (_module.Top is not { } top) return;

        foreach (var (id, title) in top.OnTop)
        {
            _onTop.Children.Add(WindowRow(title, "Let go", () =>
            {
                top.LetGo(id);
                ShowOnTop();
            }));
        }
    }

    /// <summary>
    /// The key as it stands, not as it shipped: somebody may have changed it, and another
    /// program may hold it, and a page that named a dead key would be worse than none.
    /// </summary>
    private static string DescribeShortcut(string id, HotKey unlessChanged)
    {
        foreach (var binding in ShortcutRegistry.Shared.Bindings)
        {
            if (binding.Action.Id != id) continue;

            if (binding.Current.IsEmpty) return "It has no shortcut. Give it one on the Shortcuts page.";
            return binding.IsLive
                ? $"The shortcut is {binding.Current}. You can change it on the Shortcuts page."
                : $"{binding.Current} did not take: {binding.Message} Choose another on the Shortcuts page.";
        }

        return $"The shortcut will be {unlessChanged} unless you have changed it.";
    }

    private static string Wait(int milliseconds) => milliseconds == 0
        ? "At once"
        : (milliseconds / 1000.0).ToString("0.##", CultureInfo.CurrentCulture) + " s";

    /// <summary>
    /// Adds a number from a hand-edited file to the list instead of rounding it to one
    /// that is on it, so that looking at the page cannot change the file.
    /// </summary>
    private static List<int> WithCurrent(List<int> choices, int current)
    {
        if (!choices.Contains(current)) choices.Add(current);
        choices.Sort();
        return choices;
    }

    private ComboBox Choice<T>(string spoken, IReadOnlyList<T> choices, T selected, Func<T, string> describe, Action<T> apply)
    {
        var box = new ComboBox { VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, spoken);

        foreach (var choice in choices)
        {
            var item = new ComboBoxItem { Content = describe(choice), Tag = choice };
            box.Items.Add(item);
            if (EqualityComparer<T>.Default.Equals(choice, selected)) box.SelectedItem = item;
        }

        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is not ComboBoxItem { Tag: T value }) return;
            apply(value);
            _module.Save();
        };

        return box;
    }

    // ---- pieces every page has ----

    private static StackPanel Card(string heading)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = heading, Style = Find("Heading") });
        return panel;
    }

    private static CheckBox Switch(string label, bool value, Action<bool> apply)
    {
        var box = new CheckBox { Content = label, IsChecked = value };
        box.Checked += (_, _) => apply(true);
        box.Unchecked += (_, _) => apply(false);
        return box;
    }

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        Style = Find("Hint"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 8, 0, 0),
    };

    private static Style? Find(string key) => Application.Current?.TryFindResource(key) as Style;
}
