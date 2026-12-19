// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Islet.Core;

namespace Islet.Modules.TrayTidy;

/// <summary>
/// The hidden icons, as a list you can read.
///
/// The shell's own flyout shows a grid of 16-pixel pictures and nothing else: to
/// find out what one of them is you have to hover it and wait for a tooltip. This
/// window is the same set of icons with their names written next to them, summoned
/// by a hotkey from anywhere, and clickable by the whole row.
///
/// Reading the hidden set means opening the shell's flyout for a moment — there is
/// no other way, because those icons do not exist in any tree until it is open.
/// The flyout is therefore opened and closed before this window appears, and again
/// for a moment when a row is clicked.
/// </summary>
public partial class RevealWindow : Window
{
    /// <summary>Set by the module when it is tearing the window down for real.</summary>
    internal bool ClosingForReal { get; set; }

    /// <summary>
    /// True from the moment the window is told to appear until it has actually
    /// been activated.
    ///
    /// Reading the tray means opening and closing the shell's own flyout, and that
    /// hands focus around for a few hundred milliseconds afterwards. Without this
    /// guard the deactivate handler fires during that churn and hides the window
    /// the instant it is shown — which looked exactly like the hotkey not working.
    /// </summary>
    private bool _settling;

    internal RevealWindow()
    {
        InitializeComponent();

        // Closing the window should put it away, not destroy it: the module owns
        // its lifetime and the hotkey is expected to bring the same one back.
        Closing += (_, e) =>
        {
            if (ClosingForReal) return;
            e.Cancel = true;
            Hide();
        };

        Activated += (_, _) => _settling = false;

        Deactivated += (_, _) =>
        {
            if (_settling || ClosingForReal || !IsVisible) return;
            Hide();
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Hide();
        };
    }

    /// <summary>
    /// Rescans the flyout and shows the window near the notification area.
    /// </summary>
    internal void ShowRefreshed()
    {
        IReadOnlyList<TrayItem> items;
        try
        {
            items = TrayCatalogue.Hidden();
        }
        catch (Exception ex) when (ex is System.Windows.Automation.ElementNotAvailableException
                                      or TimeoutException
                                      or InvalidOperationException)
        {
            // UI Automation talks to Explorer across a process boundary, and
            // Explorer is allowed to be busy or restarting. An empty list with an
            // explanation beats an exception dialog from a tray utility.
            Log.Write($"tray-tidy: could not read the tray ({ex.GetType().Name})");
            items = [];
        }

        Items.ItemsSource = items;
        CountText.Text = items.Count.ToString(CultureInfo.CurrentCulture);

        if (items.Count == 0)
        {
            EmptyText.Visibility = Visibility.Visible;
            EmptyText.Text = TrayScanner.HasHiddenIcons()
                ? "Windows did not hand over the hidden icons this time. Try again in a moment."
                : "No hidden-icons button on the taskbar — either nothing is hidden, or this "
                  + "copy of Windows labels that button in another language, which is the one "
                  + "thing here that only works in English.";
        }
        else
        {
            EmptyText.Visibility = Visibility.Collapsed;
        }

        PositionNearTray();

        _settling = true;
        Show();
        Activate();
        Focus();

        // If focus never arrives — something else grabbed it while the flyout was
        // closing — stop suppressing anyway, or the window would never dismiss
        // itself again.
        Dispatcher.BeginInvoke(
            () => _settling = false,
            System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private void OnRowClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string name }) return;

        Hide();

        // Invoking re-opens the shell's flyout for an instant. Doing it after this
        // window is out of the way keeps the two from fighting over foreground.
        Dispatcher.BeginInvoke(() =>
        {
            if (!TrayScanner.InvokeHidden(name))
            {
                Log.Write($"tray-tidy: '{name.Split('\n')[0]}' was no longer in the tray");
            }
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// Sizes the window to its content and puts it just above the notification
    /// area, inside the working area of whichever screen the taskbar is on.
    ///
    /// The height is measured rather than left to <c>SizeToContent</c>. On a
    /// transparent window that setting resized the frame after the content had
    /// already been arranged, leaving a band of empty desktop below the list and
    /// the last row clipped. Measuring the root and setting Height outright gives
    /// the same answer without the race.
    /// </summary>
    private void PositionNearTray()
    {
        Root.Measure(new Size(Width, double.PositiveInfinity));
        var height = Math.Ceiling(Root.DesiredSize.Height);
        if (height <= 0) height = 320;
        Height = height;

        // WorkArea is already in device-independent units, which is what Left and
        // Top want, so there is no DPI arithmetic to do here.
        var area = SystemParameters.WorkArea;

        Left = area.Right - Width - 12;
        Top = area.Bottom - height - 12;

        if (Top < area.Top) Top = area.Top;
        if (Left < area.Left) Left = area.Left;
    }
}
