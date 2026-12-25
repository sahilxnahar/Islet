// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Quick;

/// <summary>
/// The settings people dig through Windows to reach, plus the port manager,
/// in one panel near the tray.
///
/// Every tile reflects the real state of the machine rather than a remembered
/// one: the user may have changed any of these in Settings since the panel was
/// last open, and a switch that lies about what it controls is worse than no
/// switch. So the panel re-reads on every open and on a slow tick.
/// </summary>
public partial class QuickWindow : Window
{
    private readonly DispatcherTimer _tick;
    private bool _loading;
    private bool _hasBeenFocused;

    public QuickWindow()
    {
        InitializeComponent();

        _tick = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(3),
        };
        _tick.Tick += (_, _) =>
        {
            KeepAwake.ExpireIfDue();
            ReadState();
        };

        DarkTile.Checked += (_, _) => Apply(() => QuickActions.SetDarkMode(DarkTile.IsChecked == true));
        DarkTile.Unchecked += (_, _) => Apply(() => QuickActions.SetDarkMode(DarkTile.IsChecked == true));
        IconsTile.Checked += (_, _) => Apply(() => QuickActions.ToggleDesktopIcons());
        IconsTile.Unchecked += (_, _) => Apply(() => QuickActions.ToggleDesktopIcons());
        HiddenTile.Checked += (_, _) => Apply(() => QuickActions.SetHiddenFilesShown(HiddenTile.IsChecked == true));
        HiddenTile.Unchecked += (_, _) => Apply(() => QuickActions.SetHiddenFilesShown(HiddenTile.IsChecked == true));
        ExtTile.Checked += (_, _) => Apply(() => QuickActions.SetFileExtensionsShown(ExtTile.IsChecked == true));
        ExtTile.Unchecked += (_, _) => Apply(() => QuickActions.SetFileExtensionsShown(ExtTile.IsChecked == true));

        RoutedEventHandler taskbarTileChanged = (_, _) => Apply(() =>
        {
            QuickActions.SetTaskbarAutoHide(TaskbarTile.IsChecked == true);
            return true;
        });
        TaskbarTile.Checked += taskbarTileChanged;
        TaskbarTile.Unchecked += taskbarTileChanged;

        RoutedEventHandler awakeTileChanged = (_, _) => Apply(() =>
        {
            if (AwakeTile.IsChecked == true) KeepAwake.On(keepScreenOn: true, duration: null);
            else KeepAwake.Off();
            return true;
        });
        AwakeTile.Checked += awakeTileChanged;
        AwakeTile.Unchecked += awakeTileChanged;

        EmptyBinButton.Click += (_, _) => EmptyBin();
        LockButton.Click += (_, _) => { Hide(); QuickActions.LockScreen(); };

        SleepButton.Click += (_, _) =>
        {
            Hide();
            QuickActions.Sleep();
        };


        Activated += (_, _) => _hasBeenFocused = true;
        Deactivated += (_, _) => { if (_hasBeenFocused) Hide(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape) return;
            e.Handled = true;
            Hide();
        };
        Closed += (_, _) => _tick.Stop();

        SizeChanged += (_, _) => { if (IsVisible) Reposition(); };
    }

    public void ShowNearTray()
    {
        _hasBeenFocused = false;
        Opacity = 0;

        ReadState();

        // 720 suits a tall screen. On a short one the panel scrolls instead of running
        // under the taskbar.
        MaxHeight = Math.Min(720, SystemParameters.WorkArea.Height - 24);

        Show();
        Activate();
        _tick.Start();

        // Positioned after showing: with SizeToContent the height is not known
        // until WPF has laid the window out, and a zero height parks it off-screen.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Reposition);
    }

    private void Reposition()
    {
        var work = SystemParameters.WorkArea;
        var height = ActualHeight > 0 ? ActualHeight : 420;

        Left = work.Right - ActualWidth - 12;
        Top = Math.Max(work.Top + 12, work.Bottom - height - 12);
        Opacity = 1;
    }

    /// <summary>
    /// Runs a toggle's action, then re-reads the machine. If Windows refused the
    /// change, the tile snaps back rather than sitting there claiming success.
    /// </summary>
    private void Apply(Func<bool> change)
    {
        if (_loading) return;

        if (!change()) Log.Write("Quick panel: a toggle was refused by Windows");
        ReadState();
    }

    private void ReadState()
    {
        _loading = true;
        try
        {
            DarkTile.IsChecked = QuickActions.IsDarkMode();
            IconsTile.IsChecked = QuickActions.DesktopIconsVisible();
            HiddenTile.IsChecked = QuickActions.HiddenFilesShown();
            ExtTile.IsChecked = QuickActions.FileExtensionsShown();
            TaskbarTile.IsChecked = QuickActions.TaskbarAutoHides();
            AwakeTile.IsChecked = KeepAwake.IsOn;

            AwakeNote.Visibility = KeepAwake.IsOn ? Visibility.Visible : Visibility.Collapsed;
            if (KeepAwake.IsOn)
            {
                AwakeNote.Text = KeepAwake.Until is { } until
                    ? "Awake until " + until.ToString("HH:mm", CultureInfo.CurrentCulture)
                    : "Awake until you switch this off. The screen stays on too.";
            }

            var bin = QuickActions.RecycleBinSize();
            BinNote.Text = bin == 0
                ? "The Recycle Bin is empty."
                : SystemStats.FormatBytes(bin) + " in the Recycle Bin. Windows will ask you to confirm.";
        }
        finally
        {
            _loading = false;
        }
    }

    private void EmptyBin()
    {
        if (QuickActions.RecycleBinSize() == 0) return;

        // No confirmation of our own: Windows shows its own, and two dialogs for
        // one action is how people learn to click through without reading.
        QuickActions.EmptyRecycleBin();
        ReadState();
    }

}
