// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Storage;

internal enum StoragePage { Disk, Memory }

/// <summary>The page: the disk and the memory behind two buttons, each made the first time it is looked at.</summary>
internal sealed class StorageView : UserControl
{
    private readonly StorageModule _module;
    private readonly ContentControl _host = new() { Focusable = false };
    private readonly Dictionary<StoragePage, RadioButton> _buttons = [];
    private readonly TextBlock _off = Look.Hint(Tr("This is switched off. The switch is under Settings, at the top of this page."));
    private Window? _window;
    private StoragePage _page;

    internal StorageView(StorageModule module, StoragePage first)
    {
        _module = module;

        // Two of these alive at once must not share a group: see ToolPage in the app.
        var group = "storage-" + Guid.NewGuid().ToString("N");
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, Space.Lg) };
        foreach (var (page, text) in new[] { (StoragePage.Disk, Tr("Disk")), (StoragePage.Memory, Tr("Memory")) })
        {
            var button = new RadioButton { Content = text, GroupName = group, Style = Look.Find("Segment") };
            AutomationProperties.SetName(button, text);
            button.Checked += (_, _) => Put(page);
            _buttons[page] = button;
            row.Children.Add(button);
        }

        _off.Margin = new Thickness(0, 0, 0, Space.Lg);
        var root = new DockPanel();
        DockPanel.SetDock(row, Dock.Top);
        DockPanel.SetDock(_off, Dock.Top);
        root.Children.Add(row);
        root.Children.Add(_off);
        root.Children.Add(_host);
        Content = root;
        Show(first);

        IsVisibleChanged += (_, _) => Follow();
        ModuleChanged();
    }

    internal DiskView? Disk { get; private set; }

    internal MemoryView? Memory { get; private set; }

    internal void Show(StoragePage page) => _buttons[page].IsChecked = true;

    private void Put(StoragePage page)
    {
        _page = page;
        _host.Content = !_module.IsOn ? null
            : page == StoragePage.Memory ? Memory ??= new MemoryView(_module)
            : Disk ??= new DiskView(_module);
    }

    internal void ModuleChanged()
    {
        _off.Visibility = _module.IsOn ? Visibility.Collapsed : Visibility.Visible;
        if (!_module.IsOn) Forget();
        Put(_page);
    }

    /// <summary>
    /// The app window keeps its pages while it is open, and the one last looked at even after it
    /// is closed. What is on the disk is to be forgotten then, so this listens for the closing.
    /// </summary>
    private void Follow()
    {
        if (!IsVisible) return;
        if (_host.Content is null) Put(_page);
        if (_window is not null) return;
        _window = Window.GetWindow(this);
        if (_window is not null) _window.IsVisibleChanged += OnWindow;
    }

    private void OnWindow(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true) return;
        _window!.IsVisibleChanged -= OnWindow;
        _window = null;
        Forget();
    }

    internal void Forget()
    {
        Disk?.Forget();
        Memory?.Forget();
        Disk = null;
        Memory = null;
        _host.Content = null;
    }
}
