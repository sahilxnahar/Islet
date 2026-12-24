// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Islet.Modules.Files;

/// <summary>The few things all three tools do the same way.</summary>
internal static class Ui
{
    /// <summary>A live region is only read out when its owner says it changed.</summary>
    internal static void Say(TextBlock block, string text)
    {
        if (block.Text == text) return;
        block.Text = text;
        (UIElementAutomationPeer.FromElement(block) ?? UIElementAutomationPeer.CreatePeerForElement(block))
            ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    internal static void ShowIf(UIElement element, bool show) => element.Visibility = show ? Visibility.Visible : Visibility.Collapsed;

    internal static Style? Find(string key) => Application.Current?.TryFindResource(key) as Style;

    /// <summary>Fills a drop-down with the first choice picked. A choice is what it means and what it says.</summary>
    internal static void Fill<T>(ComboBox box, params (T Value, string Text)[] choices)
    {
        foreach (var (value, text) in choices)
        {
            var item = new ComboBoxItem { Content = text, Tag = value };
            System.Windows.Automation.AutomationProperties.SetName(item, text);
            box.Items.Add(item);
        }

        box.SelectedIndex = 0;
    }

    internal static T Chosen<T>(ComboBox box) => (T)((ComboBoxItem)box.SelectedItem).Tag;

    /// <summary>Takes files and folders dropped anywhere on the element.</summary>
    internal static void TakeDrops(UIElement target, Action<string[]> dropped)
    {
        target.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
            e.Handled = true;
        };
        target.Drop += (_, e) =>
        {
            e.Handled = true;

            // Never Move: that would tell the program they came from to delete them.
            e.Effects = DragDropEffects.Link;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths) dropped(paths);
        };
    }

    /// <summary>
    /// Lets the wheel carry on down the page when the list under it has reached its end. A
    /// list keeps the wheel to itself, so the page would seem to have stuck.
    /// </summary>
    internal static void PassWheelOn(ListBox list) => list.PreviewMouseWheel += (_, e) =>
    {
        if (Scroller(list) is not { } scroller) return;
        if (e.Delta > 0 ? scroller.VerticalOffset > 0 : scroller.VerticalOffset < scroller.ScrollableHeight) return;

        e.Handled = true;
        (VisualTreeHelper.GetParent(list) as UIElement)?.RaiseEvent(
            new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
    };

    private static ScrollViewer? Scroller(DependencyObject from)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child as ScrollViewer is { } found || (found = Scroller(child)!) is not null) return found;
        }

        return null;
    }
}
