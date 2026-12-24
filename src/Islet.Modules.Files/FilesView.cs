// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.Files;

internal enum FileTool { Rename, Duplicates, InUse }

/// <summary>The page: three tools behind three buttons, each built the first time it is looked at.</summary>
internal sealed class FilesView : UserControl, IRetainsWork
{
    private readonly ContentControl _host = new() { Focusable = false };
    private readonly Dictionary<FileTool, RadioButton> _buttons = [];

    private RenameView? _rename;
    private DuplicatesView? _duplicates;
    private InUseView? _inUse;

    internal FilesView(FileTool first)
    {
        // Two of these pages alive at once must not share a group: see ToolPage in the app.
        var group = "files-" + Guid.NewGuid().ToString("N");
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, Space.Lg) };

        foreach (var (tool, text) in new[]
        {
            (FileTool.Rename, "Rename files"), (FileTool.Duplicates, "Find duplicates"), (FileTool.InUse, "What is using a file"),
        })
        {
            var button = new RadioButton { Content = text, GroupName = group, Style = Ui.Find("Segment") };
            System.Windows.Automation.AutomationProperties.SetName(button, text);
            button.Checked += (_, _) => Put(tool);
            _buttons[tool] = button;
            row.Children.Add(button);
        }

        var root = new DockPanel();
        DockPanel.SetDock(row, Dock.Top);
        root.Children.Add(row);
        root.Children.Add(_host);
        Content = root;

        Show(first);
    }

    internal void Show(FileTool tool) => _buttons[tool].IsChecked = true;

    private void Put(FileTool tool)
    {
        switch (tool)
        {
            case FileTool.Duplicates: _host.Content = _duplicates ??= new DuplicatesView(); break;
            case FileTool.InUse: _host.Content = _inUse ??= new InUseView(); break;
            default: _host.Content = _rename ??= NewRename(); break;
        }
    }

    private RenameView NewRename()
    {
        var view = new RenameView();
        view.AskWho += async path =>
        {
            Show(FileTool.InUse);
            await _inUse!.AskAsync(path);
        };
        return view;
    }

    /// <summary>Stops looking. A rename is not stopped in the middle: it takes a moment, and half of one is worse.</summary>
    internal void StopWork()
    {
        _duplicates?.StopWork();
        _inUse?.StopWork();
    }

    public bool IsHoldingWork =>
        _rename is { IsHoldingWork: true } || _duplicates is { IsHoldingWork: true } || _inUse is { IsBusy: true };
}
