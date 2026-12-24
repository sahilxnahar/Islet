// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Layouts;

/// <summary>
/// The saved layouts, the sets (<see cref="SetsCard"/>), and the two options.
///
/// Every button names its layout to a screen reader: four rows of "Restore, Replace,
/// Rename, Delete" are otherwise sixteen buttons with four names. And since restoring,
/// renaming and deleting all rebuild the list, each says where the keyboard goes next;
/// WPF's answer when a focused button disappears is the top of the window.
/// </summary>
public partial class LayoutsSettingsView : UserControl
{
    private readonly LayoutsModule _module;

    private string? _renaming;
    private bool _busy;

    internal LayoutsSettingsView(LayoutsModule module)
    {
        _module = module;
        InitializeComponent();
        SetsHost.Child = new SetsCard(module);

        StartMissing.IsChecked = module.StartMissing;
        FollowMonitors.IsChecked = module.FollowMonitors;
        FollowOff.Visibility = module.IsRunning ? Visibility.Collapsed : Visibility.Visible;

        StartMissing.Checked += (_, _) => module.StartMissing = StartMissing.IsChecked == true;
        StartMissing.Unchecked += (_, _) => module.StartMissing = StartMissing.IsChecked == true;
        FollowMonitors.Checked += (_, _) => module.FollowMonitors = FollowMonitors.IsChecked == true;
        FollowMonitors.Unchecked += (_, _) => module.FollowMonitors = FollowMonitors.IsChecked == true;

        SaveButton.Click += (_, _) => Save();
        NewName.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Save();
        };

        UndoButton.Click += (_, _) => Run(module.UndoAsync, () => NewName);

        // The module outlives the page, so a page that has gone must not stay subscribed.
        Loaded += (_, _) =>
        {
            module.Changed -= OnModuleChanged;
            module.Changed += OnModuleChanged;
            Refresh();
        };
        Unloaded += (_, _) => module.Changed -= OnModuleChanged;

        Refresh();
    }

    private void OnModuleChanged(object? sender, EventArgs e)
    {
        // While a job from this page runs, the page refreshes itself when it is done.
        if (!_busy) Refresh();
    }

    private void Save()
    {
        var name = NewName.Text;

        Run(async () =>
        {
            var said = await _module.SaveAsync(name);
            if (LayoutStore.CleanName(name).Length > 0) NewName.Clear();
            return said;
        }, () => NewName);
    }

    /// <summary>Does one thing, says how it went, and puts the keyboard somewhere sensible.</summary>
    private async void Run(Func<Task<string>> what, Func<UIElement?> focusAfter)
    {
        if (_busy) return;
        _busy = true;

        string said;
        try
        {
            said = await what();
        }
        catch (Exception ex)
        {
            // An exception leaving an async void handler ends the whole app.
            Log.Write($"layouts: failed from the page ({ex.GetType().Name}: {ex.Message})");
            said = "That did not work. The details are in Islet's log.";
        }

        _busy = false;
        Refresh();
        Say(said);
        Focus(focusAfter);
    }

    private void Focus(Func<UIElement?> what) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => (what() ?? NewName).Focus());

    private void Say(string text)
    {
        Status.Text = text;
        Status.Visibility = Visibility.Visible;

        if (!AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) return;
        var peer = UIElementAutomationPeer.FromElement(Status) ?? UIElementAutomationPeer.CreatePeerForElement(Status);
        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    // ---- the list ----

    private void Refresh()
    {
        var layouts = _module.Layouts;

        List.Children.Clear();
        foreach (var layout in layouts)
            List.Children.Add(layout.Id == _renaming ? RenameRow(layout) : Row(layout));

        NoneYet.Visibility = layouts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // What was done to a set is undone beside the sets.
        var undo = _module.UndoIsOfSets ? null : _module.UndoText;
        UndoButton.Content = undo ?? "";
        UndoButton.Visibility = undo is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private Border Row(LayoutSummary layout)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = layout.Name, TextTrimming = TextTrimming.CharacterEllipsis };
        name.SetResourceReference(StyleProperty, "SubHeading");
        words.Children.Add(name);

        var detail = new TextBlock { Text = layout.Detail };
        detail.SetResourceReference(StyleProperty, "Hint");
        words.Children.Add(detail);

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };

        Add("Restore", $"Restore {layout.Name}", null,
            () => Run(() => _module.RestoreAsync(layout.Id), () => ButtonFor(layout.Id, "Restore")));
        Add("Replace", $"Replace {layout.Name} with the windows as they are now",
            "Saves the windows as they are now over this layout",
            () => Run(() => _module.SaveAsync(layout.Name), () => ButtonFor(layout.Id, "Replace")));
        Add("Rename", $"Rename {layout.Name}", null, () => BeginRename(layout.Id));
        Add("Delete", $"Delete {layout.Name}", null,
            () => Run(() => Task.FromResult(_module.Delete(layout.Id)), () => UndoButton));

        return Shell(layout, words, buttons);

        void Add(string text, string spoken, string? tip, Action click)
        {
            var button = new Button { Content = text, Tag = text, Margin = new Thickness(0, 0, 8, 0), ToolTip = tip };
            AutomationProperties.SetName(button, spoken);
            button.Click += (_, _) => click();
            buttons.Children.Add(button);
        }
    }

    private Border RenameRow(LayoutSummary layout)
    {
        var box = new TextBox
        {
            Text = layout.Name,
            Tag = "Name",
            Width = 320,
            MaxLength = LayoutStore.LongestName,
            Style = (Style)Resources["Field"],
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetName(box, $"New name for {layout.Name}");

        var keep = new Button { Content = "Save name", Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetName(keep, $"Save the new name for {layout.Name}");
        var cancel = new Button { Content = "Cancel" };
        AutomationProperties.SetName(cancel, $"Cancel renaming {layout.Name}");

        keep.Click += (_, _) => Finish();
        cancel.Click += (_, _) => Cancel();
        box.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            e.Handled = true;
            if (e.Key == Key.Enter) Finish();
            else Cancel();
        };

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(keep);
        buttons.Children.Add(cancel);
        return Shell(layout, box, buttons);

        void Finish()
        {
            var typed = box.Text;
            var said = _module.Rename(layout.Id, typed);

            // A name that was refused is left in the box to be corrected.
            if (_module.Layouts.FirstOrDefault(l => l.Id == layout.Id) is { } now &&
                now.Name != LayoutStore.CleanName(typed))
            {
                Refresh();
                if (Find(layout.Id, "Name") is TextBox again) again.Text = typed;
                Say(said);
                Focus(() => Find(layout.Id, "Name"));
                return;
            }

            _renaming = null;
            Refresh();
            Say(said);
            Focus(() => ButtonFor(layout.Id, "Rename"));
        }

        void Cancel()
        {
            _renaming = null;
            Refresh();
            Focus(() => ButtonFor(layout.Id, "Rename"));
        }
    }

    private void BeginRename(string id)
    {
        if (_busy) return;
        _renaming = id;
        Refresh();
        Focus(() =>
        {
            var box = Find(id, "Name") as TextBox;
            box?.SelectAll();
            return box;
        });
    }

    private static Border Shell(LayoutSummary layout, UIElement top, UIElement bottom)
    {
        var inside = new StackPanel();
        inside.Children.Add(top);
        inside.Children.Add(bottom);

        var row = new Border
        {
            Child = inside,
            Tag = layout.Id,
            Padding = new Thickness(0, 12, 0, 12),
            BorderThickness = new Thickness(0, 0, 0, 1),
        };
        row.SetResourceReference(Border.BorderBrushProperty, "Line");
        return row;
    }

    private Control? ButtonFor(string id, string text) => Find(id, text);

    /// <summary>A control in a layout's row, by what it is for. Null once the row has gone.</summary>
    private Control? Find(string id, string tag)
    {
        var row = List.Children.OfType<Border>().FirstOrDefault(b => (string)b.Tag == id);
        if (row?.Child is not StackPanel inside) return null;

        return inside.Children.OfType<Panel>().SelectMany(p => p.Children.OfType<Control>())
            .Concat(inside.Children.OfType<Control>())
            .FirstOrDefault(c => (c.Tag as string) == tag);
    }
}
