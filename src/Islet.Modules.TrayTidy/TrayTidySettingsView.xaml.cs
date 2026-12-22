// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.TrayTidy;

/// <summary>
/// The module's page in the Islet settings window.
///
/// Three cards, in order of how much they can actually be relied on: the reveal
/// panel and its hotkey, which work; a read-only list of what is in the tray,
/// which works; and pinning, which is measured not to work on current Windows 11
/// and says so in as many words rather than offering a dead switch.
/// </summary>
public partial class TrayTidySettingsView : UserControl
{
    /// <summary>True while a scan is in flight, so a second one is refused.</summary>
    private bool _scanning;

    private readonly TrayTidyModule _module;
    private bool _loading;

    internal TrayTidySettingsView(TrayTidyModule module)
    {
        _module = module;
        InitializeComponent();

        _loading = true;
        HotkeyBox.Text = _module.Options.Hotkey;
        EnablePinning.IsChecked = _module.Options.EnablePinning;
        PinningControls.Visibility = _module.Options.EnablePinning
            ? Visibility.Visible
            : Visibility.Collapsed;
        _loading = false;

        PinningFinding.Text = TrayTidyModule.PinningFinding;
        HotkeyStatus.Text = Describe(_module.Hotkey, _module.Options.Hotkey);

        UpdateRestoreButton();
        Loaded += (_, _) => Rescan_Internal();
    }

    private void OnApplyHotkey(object sender, RoutedEventArgs e)
    {
        var gesture = HotkeyBox.Text.Trim();

        if (!HotKey.TryParse(gesture, out _, out _))
        {
            HotkeyStatus.Text = "That is not a shortcut this can register. Try something like Ctrl+Alt+H.";
            return;
        }

        HotkeyStatus.Text = Describe(_module.ChangeHotkey(gesture), gesture);
    }

    /// <summary>
    /// One honest sentence per state.
    ///
    /// The point of going through <see cref="HotkeyState"/> rather than a boolean
    /// is the middle case: a module that is switched off holds no shortcut, and
    /// saying "taken by something else" there would send the user hunting for a
    /// conflict that does not exist. Since this module ships switched off, that
    /// was the sentence most people would have seen first.
    /// </summary>
    private static string Describe(HotkeyState state, string gesture) => state switch
    {
        HotkeyState.Active => $"Press {gesture} to open the panel.",
        HotkeyState.Refused =>
            $"Windows would not give Islet {gesture} — something else holds it. "
            + "Pick another; none is held until you do.",
        _ => $"Saved as {gesture}. Turn Tray tidy on above and it takes that shortcut — "
             + "nothing is held while the module is off.",
    };

    private void OnOpenPanel(object sender, RoutedEventArgs e)
    {
        if (!_module.IsRunning)
        {
            // ShowPanel refuses while stopped, and a button that visibly does
            // nothing is the same failure in a different place.
            HotkeyStatus.Text = "Turn Tray tidy on above first — it is switched off.";
            return;
        }

        _module.ShowPanel();
    }

    private void OnRescan(object sender, RoutedEventArgs e) => Rescan_Internal();

    /// <summary>
    /// Scan for tray icons without freezing the page while it happens.
    ///
    /// <see cref="TrayCatalogue.All"/> walks Explorer's notification area through UI
    /// Automation, which is a cross-process call into another program's visual tree.
    /// It took between 880 and 1220 ms on the machine this was written on, and it has
    /// a timeout path, so there is no upper bound worth relying on. Running it in the
    /// Loaded handler made opening this page the slowest thing in Islet: the window
    /// sat there, not repainting, for about a second.
    ///
    /// The scan now happens on the thread pool and the page is drawn immediately.
    /// Re-entry is refused rather than queued — pressing Rescan twice should not start
    /// two walks of Explorer — and the result is applied on the UI thread.
    /// </summary>
    private async void Rescan_Internal()
    {
        if (_scanning) return;
        _scanning = true;
        Rescan.IsEnabled = false;
        ScanStatus.Text = "Asking Windows which icons are there…";

        IReadOnlyList<TrayItem>? items = null;
        string? failure = null;

        try
        {
            items = await Task.Run(TrayCatalogue.All).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is System.Windows.Automation.ElementNotAvailableException
                                      or TimeoutException
                                      or InvalidOperationException)
        {
            Log.Write($"tray-tidy: scan failed ({ex.GetType().Name})");
            failure = "Windows would not hand over the list just now. Try Rescan again.";
        }
        finally
        {
            _scanning = false;
            Rescan.IsEnabled = true;
        }

        if (items is null)
        {
            ScanStatus.Text = failure ?? "The scan did not finish.";
            return;
        }

        IconList.ItemsSource = items;

        var hidden = items.Count(i => i.IsHidden);
        ScanStatus.Text = string.Format(
            CultureInfo.CurrentCulture,
            "{0} icon(s): {1} on the taskbar, {2} hidden.",
            items.Count, items.Count - hidden, hidden);

        // Only icons with a registry row can be pinned at all — the flag lives in
        // that row, so an unmatched icon has nowhere to write it.
        PinList.ItemsSource = items.Where(i => i.Entry is not null).ToList();
    }

    private void OnPinningChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        var on = EnablePinning.IsChecked == true;
        _module.Options.EnablePinning = on;
        _module.Options.Save();

        PinningControls.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnPinToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (sender is not CheckBox { Tag: string key } box) return;

        var wanted = box.IsChecked == true;
        var ok = _module.SetPinned(key, wanted);

        PinStatus.Text = ok
            ? "Written. Check the taskbar: on this Windows build the icon is likely to vanish from the flyout without appearing on the taskbar."
            : "Windows refused the change — that icon's registry entry has gone.";

        UpdateRestoreButton();
    }

    private void OnRestoreAll(object sender, RoutedEventArgs e)
    {
        var n = _module.RestoreAll();
        PinStatus.Text = n == 0
            ? "Nothing to put back."
            : string.Format(CultureInfo.CurrentCulture, "{0} icon(s) put back as they were.", n);

        UpdateRestoreButton();
        Rescan_Internal();
    }

    private void UpdateRestoreButton() =>
        RestoreAll.IsEnabled = _module.Options.Changed.Count > 0;
}
