// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Watch;

/// <summary>
/// Where watches are made, chosen between and thrown away.
///
/// A workspace rather than a settings page. Settings are things you set once; this
/// is a list you come back to — the build log on Monday, the render progress on
/// Tuesday — and it belongs with the tools, not with the preferences.
///
/// Built in code for the same reason as the Display module's page: it is a list of a
/// length nobody knows, and the loop that builds the cards is easier to follow than
/// a template over them.
/// </summary>
internal sealed class WatchWorkspaceView : UserControl
{
    private readonly WatchModule _module;
    private readonly StackPanel _cards;
    private readonly TextBlock _status;
    private readonly TextBlock _empty;

    public WatchWorkspaceView(WatchModule module)
    {
        _module = module ?? throw new ArgumentNullException(nameof(module));

        _cards = new StackPanel();

        _status = new TextBlock { FontSize = TypeScale.Caption, Margin = new Thickness(0, 0, 0, 16) };
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Muted");

        _empty = new TextBlock
        {
            Text = "No watches yet. Pick a window, drag a box over the part you want to keep an eye on, " +
                   "and it will show in the island when you point at it.",
            FontSize = TypeScale.Body,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 520,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 16),
        };
        _empty.SetResourceReference(TextBlock.ForegroundProperty, "Muted");

        var root = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };
        root.Children.Add(Intro());
        root.Children.Add(_status);
        root.Children.Add(_empty);
        root.Children.Add(_cards);

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = root,
        };

        Build();

        Loaded += (_, _) => Build();
    }

    private StackPanel Intro()
    {
        var title = new TextBlock
        {
            // Subtitle rather than Title: the window chrome already puts "Watch"
            // above this at Title, and two of the same size stacked read as one
            // heading printed twice rather than as a page and a section in it.
            Text = "Watch",
            FontSize = TypeScale.Subtitle,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 8),
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Ink");

        var blurb = new TextBlock
        {
            Text = "Keep part of another window visible in the island while that window is behind " +
                   "everything else — a build log, a progress bar, a timer. Nothing leaves this machine.",
            FontSize = TypeScale.Body,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 560,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 16),
        };
        blurb.SetResourceReference(TextBlock.ForegroundProperty, "Muted");

        var add = new Button
        {
            Content = "Watch a window\u2026",
            Padding = new Thickness(16, 8, 16, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 16),
        };
        add.Click += (_, _) => AddWatch();

        var stack = new StackPanel();
        stack.Children.Add(title);
        stack.Children.Add(blurb);

        if (!_module.IsAvailable)
        {
            var warning = new TextBlock
            {
                Text = _module.UnavailableReason,
                FontSize = TypeScale.Body,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 560,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 16),
            };
            warning.SetResourceReference(TextBlock.ForegroundProperty, "Bad");
            stack.Children.Add(warning);
        }
        else
        {
            stack.Children.Add(add);
        }

        return stack;
    }

    private void Build()
    {
        _cards.Children.Clear();

        var watches = _module.Watches;
        _empty.Visibility = watches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _status.Text = _module.Describe();

        for (var i = 0; i < watches.Count; i++)
        {
            _cards.Children.Add(Card(watches[i], i + 1, watches.Count));
        }
    }

    private Border Card(WatchEntry watch, int position, int total)
    {
        var isActive = _module.ActiveId == watch.Id;

        // Two watches of the same window have the same name, and on this machine
        // seven of them do. The position is the only short thing that always tells
        // one row from another, so it rides along in every spoken name.
        var which = string.Create(
            CultureInfo.InvariantCulture, $"{watch.Name}, watch {position} of {total}");

        var name = new TextBlock
        {
            Text = watch.Name,
            FontSize = TypeScale.Body,
            FontWeight = FontWeights.SemiBold,
        };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Ink");

        var detail = new TextBlock
        {
            Text = Summarise(watch),
            FontSize = TypeScale.Caption,
            Margin = new Thickness(0, 4, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        detail.SetResourceReference(TextBlock.ForegroundProperty, "Muted");

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(name);
        left.Children.Add(detail);

        var show = new Button
        {
            Content = isActive ? "Showing" : "Show",
            IsEnabled = !isActive,
            Padding = new Thickness(16, 4, 16, 4),
            Margin = new Thickness(0, 0, 8, 0),
        };
        // Spoken, each button carries the window it acts on. Printed, the card's own
        // heading says which watch this row is; heard, seven rows of "Show, Edit,
        // Remove" are twenty-one identical buttons and no way to tell them apart.
        AutomationProperties.SetName(
            show, (isActive ? "Showing " : "Show ") + which);
        show.Click += (_, _) =>
        {
            _module.SetActive(watch.Id);
            Build();
        };

        var edit = new Button
        {
            Content = "Edit\u2026",
            Padding = new Thickness(16, 4, 16, 4),
            Margin = new Thickness(0, 0, 8, 0),
        };
        AutomationProperties.SetName(edit, "Edit " + which);
        edit.Click += (_, _) => EditWatch(watch);

        var remove = new Button
        {
            Content = "Remove",
            Padding = new Thickness(16, 4, 16, 4),
        };
        AutomationProperties.SetName(remove, "Remove " + which);
        remove.Click += (_, _) =>
        {
            _module.Remove(watch.Id);
            Build();
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        buttons.Children.Add(show);
        buttons.Children.Add(edit);
        buttons.Children.Add(remove);

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(left);
        Grid.SetColumn(buttons, 1);
        row.Children.Add(buttons);

        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(2),
            Padding = new Thickness(16, 12, 16, 12),
            Margin = new Thickness(0, 0, 0, 12),
            MaxWidth = 720,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = row,
        };
        card.SetResourceReference(Border.BackgroundProperty, "Surface");
        card.SetResourceReference(Border.BorderBrushProperty, isActive ? "Accent" : "Line");

        return card;
    }

    private static string Summarise(WatchEntry watch)
    {
        var region = watch.Region;
        var rate = watch.Fps == 1 ? "1 frame a second" : $"{watch.Fps} frames a second";

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{region.Width}\u00d7{region.Height} at {region.X},{region.Y}  \u00b7  windows titled \u201c{watch.Pattern}\u201d  \u00b7  {rate}");
    }

    private void AddWatch()
    {
        var made = _module.PickWatch(Window.GetWindow(this), null);
        if (made) Build();
    }

    private void EditWatch(WatchEntry watch)
    {
        var changed = _module.PickWatch(Window.GetWindow(this), watch);
        if (changed) Build();
    }
}
