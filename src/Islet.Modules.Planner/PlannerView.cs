// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Planner;

/// <summary>The page: three parts behind three buttons, each built the first time it is looked at.</summary>
internal sealed class PlannerView : UserControl, IRetainsWork
{
    private readonly PlannerModule _module;
    private readonly ContentControl _host = new() { Focusable = false };
    private readonly Dictionary<PlannerTab, RadioButton> _buttons = [];

    private TodoView? _todo;
    private CalendarView? _calendar;
    private NotesView? _notes;

    internal PlannerView(PlannerModule module, PlannerTab first)
    {
        _module = module;

        // Two of these pages alive at once must not share a group.
        var group = "planner-" + Guid.NewGuid().ToString("N");
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, Space.Lg) };
        foreach (var (tab, text) in new[] { (PlannerTab.Todo, Tr("To-do")), (PlannerTab.Calendar, Tr("Calendar")), (PlannerTab.Notes, Tr("Sticky notes")) })
        {
            var button = new RadioButton { Content = text, GroupName = group, Style = Look.Find("Segment") };
            AutomationProperties.SetName(button, text);
            button.Checked += (_, _) => Put(tab);
            _buttons[tab] = button;
            row.Children.Add(button);
        }

        var root = new DockPanel();
        DockPanel.SetDock(row, Dock.Top);
        root.Children.Add(row);
        root.Children.Add(new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _host,
        });
        Content = root;
        Go(first);
    }

    /// <summary>A to-do half typed.</summary>
    public bool IsHoldingWork => _todo is { IsHoldingWork: true };

    internal void Go(PlannerTab tab) => _buttons[tab].IsChecked = true;

    /// <summary>Puts a sentence in the field, for somebody to look at.</summary>
    internal void Type(string sentence)
    {
        Go(PlannerTab.Todo);
        _todo!.Type(sentence);
    }

    private void Put(PlannerTab tab) => _host.Content = tab switch
    {
        PlannerTab.Calendar => _calendar ??= new CalendarView(_module, day =>
        {
            Go(PlannerTab.Todo);
            _todo!.TypeFor(day);
        }),
        PlannerTab.Notes => _notes ??= new NotesView(_module),
        _ => _todo ??= new TodoView(_module),
    };

    /// <summary>What each part says when it cannot do its work, over what it shows.</summary>
    internal static void SayTrouble(PlannerModule module, TextBlock trouble, Button retry, FrameworkElement page, string? what)
    {
        Look.Say(trouble, module.IsRunning ? what : Tr("This is switched off, so nothing here is said or shown. The switch is under Settings, at the top of this page."));
        retry.Visibility = module.IsRunning && module.IsLocked ? Visibility.Visible : Visibility.Collapsed;
        page.Visibility = module.IsRunning && !(module.IsLocked && what is not null) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A picture for a button. A block of its own, because the app's text has a font of its own.</summary>
    internal static TextBlock Icon(string glyph) => new()
    {
        Text = glyph,
        FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
        FontSize = 12,
        Style = null,
    };

    internal static Button Retry(PlannerModule module)
    {
        var button = Look.Button(Tr("Try again"), Tr("Try to read the file again"), module.Open);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Margin = new Thickness(0, Space.Md, 0, Space.Md);
        return button;
    }
}
