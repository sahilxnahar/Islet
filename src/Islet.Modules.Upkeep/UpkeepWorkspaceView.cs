// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.Upkeep;

/// <summary>
/// The five pages, with a switch between them.
///
/// Each page is built the first time it is looked at, not when the module starts
/// and not when this view is created. The disk page alone holds a row per place it
/// measured and a survey; the updates page holds a console; the uninstall page
/// reads four sources and can hold several hundred rows. Building all five at
/// sign-in for a window most sessions never open is the cost this suite exists to
/// avoid.
/// </summary>
internal sealed class UpkeepWorkspaceView : UserControl, IRetainsWork, IDisposable
{
    private readonly ContentControl _host = new();
    private SpaceView? _space;
    private UpdatesView? _updates;
    private UninstallView? _uninstall;
    private MessagingView? _messaging;
    private InstallView? _install;

    internal UpkeepWorkspaceView()
    {
        var disk = new RadioButton
        {
            Content = "Disk space",
            Style = Find("Segment"),
            IsChecked = true,
            GroupName = "upkeep",
        };
        var apps = new RadioButton
        {
            Content = "App updates",
            Style = Find("Segment"),
            GroupName = "upkeep",
        };

        var uninstall = new RadioButton
        {
            Content = "Uninstall",
            Style = Find("Segment"),
            GroupName = "upkeep",
        };

        var messaging = new RadioButton
        {
            Content = "Chat downloads",
            Style = Find("Segment"),
            GroupName = "upkeep",
        };

        var install = new RadioButton
        {
            Content = "Get apps",
            Style = Find("Segment"),
            GroupName = "upkeep",
        };

        disk.Checked += (_, _) => ShowSpace();
        install.Checked += (_, _) => ShowInstall();
        apps.Checked += (_, _) => ShowUpdates();
        uninstall.Checked += (_, _) => ShowUninstall();
        messaging.Checked += (_, _) => ShowMessaging();

        var switcher = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 16),
        };
        switcher.Children.Add(disk);
        switcher.Children.Add(apps);
        switcher.Children.Add(install);
        switcher.Children.Add(uninstall);
        switcher.Children.Add(messaging);

        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(switcher, Dock.Top);
        root.Children.Add(switcher);
        root.Children.Add(_host);

        Content = root;

        // The house scrollbar, for everything on both pages. Theme.xaml keys it
        // rather than making it the default, so a view that wants it says so —
        // and without this the pages get the stock Windows one, which is twice
        // the width and the wrong colour in either palette.
        if (Application.Current?.TryFindResource("ThinScrollBar") is System.Windows.Style thin)
        {
            Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = thin;
        }

        ShowSpace();

        // The app window drops a page it is not showing when it closes, and this is
        // where the two inner pages let go of what they are holding. Only when
        // nothing is running: the host keeps a view whose IsHoldingWork is true, and
        // tearing it down here anyway would make that promise worthless.
        Unloaded += (_, _) =>
        {
            if (IsHoldingWork) return;

            Dispose();
        };
    }

    /// <summary>
    /// True while either page has something running. The app window drops the views
    /// of pages nobody is looking at when it closes; a scan half-way through several
    /// large trees, or an upgrade mid-install, is not something to throw away.
    /// </summary>
    public bool IsHoldingWork =>
        (_space?.IsHoldingWork ?? false)
        || (_updates?.IsHoldingWork ?? false)
        || (_uninstall?.IsHoldingWork ?? false)
        || (_messaging?.IsHoldingWork ?? false)
        || (_install?.IsHoldingWork ?? false);

    public void Dispose()
    {
        _space?.Dispose();
        _updates?.Dispose();
        _uninstall?.Dispose();
        _messaging?.Dispose();
        _install?.Dispose();
    }

    private void ShowSpace()
    {
        _space ??= new SpaceView();
        _host.Content = _space;
    }

    private void ShowUpdates()
    {
        _updates ??= new UpdatesView();
        _host.Content = _updates;
    }

    private void ShowInstall()
    {
        _install ??= new InstallView();
        _host.Content = _install;
    }

    private void ShowUninstall()
    {
        _uninstall ??= new UninstallView();
        _host.Content = _uninstall;
    }

    private void ShowMessaging()
    {
        _messaging ??= new MessagingView();
        _host.Content = _messaging;
    }

    private static System.Windows.Style? Find(string key) =>
        Application.Current?.TryFindResource(key) as System.Windows.Style;
}
