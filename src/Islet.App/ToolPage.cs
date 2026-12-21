// Islet — a free, open-source utility suite for Windows.
// Copyright © 2026 Sahil Nahar. MIT licensed.

using System.Windows;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.App;

/// <summary>
/// One sidebar row for a module that has both a tool and settings.
///
/// Five modules implement <see cref="IWorkspaceModule"/>, and the sidebar used to
/// list each of them twice: once under TOOLS for the tool, once under MODULES for
/// the switch and the settings. "Text replacements" and "Convert" appeared
/// verbatim twice in one list. The split was real — open it, versus configure it —
/// but nothing on screen said so, and the same word twice reads as a bug rather
/// than as a distinction.
///
/// So there is one row per module now, and the two halves live behind a pair of
/// segments at the top of the page.
///
/// Both halves are built on first use and then kept, because the tool half is the
/// expensive one (the replacements editor carries the whole list) and swapping
/// back and forth should not rebuild it. <see cref="IRetainsWork"/> is forwarded
/// to the tool: MainWindow drops the pages you are not looking at when the window
/// closes, and a half-finished conversion or an unsaved edit has to be able to
/// say no.
/// </summary>
public sealed class ToolPage : UserControl, IRetainsWork
{
    private readonly Func<object> _buildTool;
    private readonly Func<object> _buildSettings;
    private readonly ContentControl _host = new();

    private object? _tool;
    private object? _settings;

    public ToolPage(string toolName, Func<object> buildTool, Func<object> buildSettings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        ArgumentNullException.ThrowIfNull(buildTool);
        ArgumentNullException.ThrowIfNull(buildSettings);
        _buildTool = buildTool;
        _buildSettings = buildSettings;

        var segments = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 16),
        };

        // The group name has to be unique per page: two ToolPages alive at once
        // inside one window would otherwise share a group, and selecting a segment
        // on one would clear the other's.
        var group = "tool-" + Guid.NewGuid().ToString("N");

        var toolButton = Segment(toolName, group, isTool: true);
        var settingsButton = Segment("Settings", group, isTool: false);
        segments.Children.Add(toolButton);
        segments.Children.Add(settingsButton);

        var root = new DockPanel();
        DockPanel.SetDock(segments, Dock.Top);
        root.Children.Add(segments);
        root.Children.Add(_host);
        Content = root;

        toolButton.IsChecked = true;
    }

    private RadioButton Segment(string text, string group, bool isTool)
    {
        var button = new RadioButton
        {
            Content = text,
            GroupName = group,
            Style = (Style)Application.Current.FindResource("Segment"),
        };

        button.Checked += (_, _) => _host.Content = isTool
            ? _tool ??= _buildTool()
            : _settings ??= _buildSettings();

        return button;
    }

    /// <summary>
    /// True while the tool half has something the user would lose. The settings
    /// half never holds work: it writes each change as it is made.
    /// </summary>
    public bool IsHoldingWork => _tool is IRetainsWork { IsHoldingWork: true };
}
