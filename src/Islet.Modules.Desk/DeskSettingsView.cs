// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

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
        Content = root;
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
