// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.MenuBar;

/// <summary>
/// The menu bar's own settings. Saved and applied as they change, with no Apply
/// button: the bar is on screen while you are editing it, so the result is visible.
/// </summary>
public partial class MenuBarSettingsView : UserControl
{
    private readonly Settings _settings;
    private readonly Action _apply;
    private bool _loading = true;

    internal MenuBarSettingsView(Settings settings, Action apply)
    {
        _settings = settings;
        _apply = apply;

        InitializeComponent();

        Load();

        foreach (var box in new[] { BarLogo, BarCpu, BarMemory, BarGpu, BarDisk, BarNetwork,
                                    BarFans, BarBattery, BarDate, BarClock, Bar24Hour })
        {
            box.Click += (_, _) => OnChanged();
        }

        BarHeight.ValueChanged += (_, _) =>
        {
            BarHeightValue.Text = ((int)BarHeight.Value).ToString(CultureInfo.CurrentCulture) + " px";
            OnChanged();
        };

        BarRate.ValueChanged += (_, _) =>
        {
            BarRateValue.Text = RateText(BarRate.Value);
            OnChanged();
        };
    }

    private void Load()
    {
        _loading = true;

        BarLogo.IsChecked = _settings.MenuBarShowLogo;
        BarCpu.IsChecked = _settings.MenuBarShowCpu;
        BarMemory.IsChecked = _settings.MenuBarShowMemory;
        BarGpu.IsChecked = _settings.MenuBarShowGpu;
        BarDisk.IsChecked = _settings.MenuBarShowDisk;
        BarNetwork.IsChecked = _settings.MenuBarShowNetwork;
        BarFans.IsChecked = _settings.MenuBarShowFans;
        BarBattery.IsChecked = _settings.MenuBarShowBattery;
        BarDate.IsChecked = _settings.MenuBarShowDate;
        BarClock.IsChecked = _settings.MenuBarShowClock;
        Bar24Hour.IsChecked = _settings.MenuBarUse24Hour;

        BarHeight.Value = _settings.MenuBarHeight;
        BarHeightValue.Text = ((int)_settings.MenuBarHeight).ToString(CultureInfo.CurrentCulture) + " px";
        BarRate.Value = _settings.MenuBarUpdateSeconds;
        BarRateValue.Text = RateText(_settings.MenuBarUpdateSeconds);

        _loading = false;
    }

    private void OnChanged()
    {
        if (_loading) return;

        _settings.MenuBarShowLogo = BarLogo.IsChecked == true;
        _settings.MenuBarShowCpu = BarCpu.IsChecked == true;
        _settings.MenuBarShowMemory = BarMemory.IsChecked == true;
        _settings.MenuBarShowGpu = BarGpu.IsChecked == true;
        _settings.MenuBarShowDisk = BarDisk.IsChecked == true;
        _settings.MenuBarShowNetwork = BarNetwork.IsChecked == true;
        _settings.MenuBarShowFans = BarFans.IsChecked == true;
        _settings.MenuBarShowBattery = BarBattery.IsChecked == true;
        _settings.MenuBarShowDate = BarDate.IsChecked == true;
        _settings.MenuBarShowClock = BarClock.IsChecked == true;
        _settings.MenuBarUse24Hour = Bar24Hour.IsChecked == true;
        _settings.MenuBarHeight = BarHeight.Value;
        _settings.MenuBarUpdateSeconds = BarRate.Value;

        _settings.Save();
        _apply();
    }

    /// <summary>"every second" reads better than "1 s" for the common case.</summary>
    private static string RateText(double seconds) =>
        (int)seconds == 1
            ? "every second"
            : "every " + ((int)seconds).ToString(CultureInfo.CurrentCulture) + " seconds";
}
