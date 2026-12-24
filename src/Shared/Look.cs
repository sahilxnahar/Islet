// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;
using Islet.Core;

// Islet.App has Windows Forms as well, for its tray icon, and that has one of each of these.
using Control = System.Windows.Controls.Control;
using Panel = System.Windows.Controls.Panel;
using TextBox = System.Windows.Controls.TextBox;
using TextBoxBase = System.Windows.Controls.Primitives.TextBoxBase;

namespace Islet.Shared;

/// <summary>
/// Pieces that pages and notices written in C# are built from, in the app's own look. Built
/// into each module that uses it, like everything in this folder.
/// </summary>
internal static class Look
{
    /// <summary>The size of an explanation and of a field's label; HintSize in Theme.xaml.</summary>
    internal const double Secondary = 13;

    internal static Style? Find(string key) => Application.Current?.TryFindResource(key) as Style;

    internal static TextBlock Text(string text, string ink = "Ink", double size = TypeScale.Body)
    {
        var block = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
        block.SetResourceReference(TextBlock.ForegroundProperty, ink);
        return block;
    }

    internal static TextBlock Hint(string text) => new()
    {
        Text = text,
        Style = Find("Hint"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, Space.Sm, 0, 0),
    };

    internal static StackPanel Card(Panel page, string heading)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = heading, Style = Find("Heading") });
        page.Children.Add(new Border { Style = Find("Card"), Child = panel });
        return panel;
    }

    /// <param name="spoken">What a screen reader says. Needed wherever two buttons would otherwise say the same.</param>
    internal static Button Button(string label, string? spoken, Action click, bool primary = false)
    {
        var button = new Button
        {
            Content = label,
            Style = Find(primary ? "PrimaryButton" : "GhostButton"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, Space.Sm, 0),
        };
        AutomationProperties.SetName(button, spoken ?? label);
        button.Click += (_, _) => click();
        return button;
    }

    internal static TextBox Field(string spoken, double width, int longest)
    {
        var box = new TextBox
        {
            Width = width,
            MaxLength = longest,
            Padding = new Thickness(6, 5, 6, 5),
            FontSize = TypeScale.Body,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        box.SetResourceReference(Control.BackgroundProperty, "Sunken");
        box.SetResourceReference(Control.ForegroundProperty, "Ink");
        box.SetResourceReference(Control.BorderBrushProperty, "LineHi");
        box.SetResourceReference(TextBoxBase.CaretBrushProperty, "Ink");
        AutomationProperties.SetName(box, spoken);
        return box;
    }

    /// <summary>
    /// A long explanation, folded behind "More about this" until somebody wants it. What it
    /// is about goes in the name, because a page may have several and a screen reader lists
    /// them without the headings they are under.
    ///
    /// For background and reasons. Not for a warning, a cost, or anything a person ought to
    /// know before they turn the thing on: those stay where they can be seen.
    /// </summary>
    internal static StackPanel More(string about, params string[] paragraphs)
    {
        var folded = new StackPanel { Visibility = Visibility.Collapsed };
        foreach (var paragraph in paragraphs)
        {
            var hint = Hint(paragraph);
            hint.Margin = new Thickness(0, 0, 0, Space.Sm);
            folded.Children.Add(hint);
        }

        var more = new ToggleButton { Content = "More about this", Style = Find("MoreButton") };
        AutomationProperties.SetName(more, "More about " + about);
        more.Checked += (_, _) =>
        {
            folded.Visibility = Visibility.Visible;
            if (SystemParameters.ClientAreaAnimation)
            {
                folded.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)) { FillBehavior = FillBehavior.Stop });
            }
        };
        more.Unchecked += (_, _) => folded.Visibility = Visibility.Collapsed;

        return new StackPanel { Margin = new Thickness(0, Space.Xs, 0, 0), Children = { more, folded } };
    }

    /// <summary>A label over a field.</summary>
    internal static StackPanel Labelled(string label, UIElement field)
    {
        var name = Text(label, "Muted", Secondary);
        name.Margin = new Thickness(0, 0, 0, Space.Xs);
        var panel = new StackPanel { Margin = new Thickness(0, Space.Md, Space.Md, 0) };
        panel.Children.Add(name);
        panel.Children.Add(field);
        return panel;
    }

    /// <summary>Checked and Unchecked, never Click, which a screen reader does not raise.</summary>
    internal static CheckBox Tick(string label, bool value, Action<bool> apply)
    {
        var box = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, Space.Md, 0, 0) };
        AutomationProperties.SetName(box, label);
        box.Checked += (_, _) => apply(true);
        box.Unchecked += (_, _) => apply(false);
        return box;
    }

    internal static ComboBox Choice<T>(string spoken, IEnumerable<T> choices, T selected, Func<T, string> describe, Action<T> apply)
    {
        var box = new ComboBox { MinWidth = 200, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(box, spoken);

        foreach (var choice in choices)
        {
            var item = new ComboBoxItem { Content = describe(choice), Tag = choice };
            box.Items.Add(item);
            if (EqualityComparer<T>.Default.Equals(choice, selected)) box.SelectedItem = item;
        }

        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is ComboBoxItem { Tag: T value }) apply(value);
        };
        return box;
    }

    /// <summary>Changes a line and has a screen reader say it.</summary>
    internal static void Say(TextBlock block, string? text, AutomationLiveSetting how = AutomationLiveSetting.Polite)
    {
        block.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        if (block.Text == (text ?? "")) return;

        block.Text = text ?? "";
        Announce(block, how);
    }

    internal static void Announce(TextBlock block, AutomationLiveSetting how)
    {
        AutomationProperties.SetLiveSetting(block, how);
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(block)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
