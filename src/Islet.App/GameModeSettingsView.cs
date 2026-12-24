// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Islet.Core;
using Islet.Shared;

namespace Islet.App;

/// <summary>
/// What game mode does when it is switched on, and which apps it closes.
///
/// Nothing is ticked to begin with. This module is the one that changes how the
/// machine behaves, so every part of it is something the user chose.
/// </summary>
public sealed class GameModeSettingsView : UserControl
{
    private readonly Settings _settings;
    private readonly StackPanel _apps = new();
    private bool _loading = true;

    public GameModeSettingsView(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;

        // Which of these to close is a list to choose from, not a row of settings.
        _apps.SetValue(SettingRows.IsListProperty, true);

        var highPerformance = new CheckBox
        {
            Content = "Switch to the High performance power plan",
            IsChecked = settings.GameModeHighPerformance,
        };
        RoutedEventHandler highPerformanceChanged = (_, _) =>
        {
            _settings.GameModeHighPerformance = highPerformance.IsChecked == true;
            _settings.Save();
        };
        highPerformance.Checked += highPerformanceChanged;
        highPerformance.Unchecked += highPerformanceChanged;

        var silence = new CheckBox
        {
            Content = "Turn on Do Not Disturb",
            IsChecked = settings.GameModeSilenceNotifications,
            Margin = new Thickness(0, 12, 0, 0),
        };
        RoutedEventHandler silenceChanged = (_, _) =>
        {
            _settings.GameModeSilenceNotifications = silence.IsChecked == true;
            _settings.Save();
        };
        silence.Checked += silenceChanged;
        silence.Unchecked += silenceChanged;

        var whatItDoes = new StackPanel();
        whatItDoes.Children.Add(Heading("WHEN GAME MODE IS ON"));
        whatItDoes.Children.Add(highPerformance);
        whatItDoes.Children.Add(silence);
        whatItDoes.Children.Add(Hint(
            "Notifications, Islet's own alerts included, wait in the notification centre. "
            + "Both are put back the moment you turn game mode off."));
        whatItDoes.Children.Add(Look.More("what game mode puts back",
            "If Islet is killed or crashes while game mode is on, the next start puts both "
            + "of them back instead."));

        var refresh = new Button
        {
            Content = "Refresh the list",
            Style = (Style)Application.Current.FindResource("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 12, 0, 0),
        };
        refresh.Click += (_, _) => BuildAppList();

        var appsCard = new StackPanel();
        appsCard.Children.Add(Heading("APPS TO CLOSE"));
        var appsBox = new Border
        {
            CornerRadius = new CornerRadius(7),
            BorderThickness = new Thickness(2),
            Padding = new Thickness(12, 8, 12, 8),
            Child = new ScrollViewer
            {
                Focusable = false,
                MaxHeight = 200,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = _apps,
            },
        };
        appsBox.SetResourceReference(Border.BackgroundProperty, "Sunken");
        appsBox.SetResourceReference(Border.BorderBrushProperty, "Line");
        appsCard.Children.Add(appsBox);
        appsCard.Children.Add(Hint(
            "Nothing is ticked to begin with. Islet asks each app to close the way "
            + "clicking its X does, so anything with unsaved work can still stop and ask you."));
        appsCard.Children.Add(refresh);

        var stack = new StackPanel();
        stack.Children.Add(Card(whatItDoes));
        stack.Children.Add(Card(appsCard));

        Content = new ScrollViewer
        {
            Focusable = false,
            Content = stack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 12, 0),
        };

        BuildAppList();
        _loading = false;
    }

    /// <summary>
    /// Lists what is running now, ticking anything already chosen. Apps come and go,
    /// so a saved name that is not running stays in the list and stays ticked —
    /// forgetting the choice because the app happens to be closed would be worse.
    /// </summary>
    private void BuildAppList()
    {
        _apps.Children.Clear();

        var chosen = new HashSet<string>(_settings.GameModeAppsToClose, StringComparer.OrdinalIgnoreCase);
        var names = new SortedSet<string>(GameMode.RunningApps(), StringComparer.OrdinalIgnoreCase);
        foreach (var saved in chosen) names.Add(saved);

        if (names.Count == 0)
        {
            var none = new TextBlock
            {
                Text = "Nothing with a window is running.",
                FontSize = TypeScale.Caption,
            };
            none.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
            _apps.Children.Add(none);
            return;
        }

        foreach (var name in names)
        {
            var box = new CheckBox
            {
                Content = name,
                IsChecked = chosen.Contains(name),
                Margin = new Thickness(0, 4, 0, 4),
                Tag = name,
            };
            box.Checked += (_, _) => OnAppsChanged();
            box.Unchecked += (_, _) => OnAppsChanged();
            _apps.Children.Add(box);
        }
    }

    private void OnAppsChanged()
    {
        if (_loading) return;

        _settings.GameModeAppsToClose = [.. _apps.Children.OfType<CheckBox>()
            .Where(b => b.IsChecked == true)
            .Select(b => (string)b.Tag)];

        _settings.Save();
    }

    private static TextBlock Heading(string text) => new()
    {
        Text = text,
        Style = (Style)Application.Current.FindResource("Heading"),
    };

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        Style = (Style)Application.Current.FindResource("Hint"),
        Margin = new Thickness(0, 12, 0, 0),
    };

    private static Border Card(UIElement content) => new()
    {
        Style = (Style)Application.Current.FindResource("Card"),
        Child = content,
    };
}
