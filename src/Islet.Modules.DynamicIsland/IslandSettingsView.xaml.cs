// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// The island's own settings, on the island's own page.
///
/// Saved the moment anything changes, and applied straight away: the island moves
/// as you pick a corner, which answers "did that do anything?" without a word.
/// </summary>
public partial class IslandSettingsView : UserControl
{
    private readonly Settings _settings;
    private readonly Action _apply;
    private bool _loading = true;

    internal IslandSettingsView(Settings settings, Action apply)
    {
        _settings = settings;
        _apply = apply;

        InitializeComponent();

        Load();

        foreach (var box in new[] { ShowClock, ShowDate, ShowBattery, ShowStats, ShowMedia,
                                    AutoHide, Use24Hour, ShowSeconds })
        {
            box.Click += (_, _) => OnChanged();
        }

        foreach (var anchor in new[] { AnchorTopCentre, AnchorTopLeft, AnchorTopRight, AnchorBottom })
        {
            anchor.Checked += (_, _) => OnChanged();
        }
    }

    private void Load()
    {
        _loading = true;

        switch (_settings.IslandAnchor)
        {
            case IslandAnchor.TopLeft: AnchorTopLeft.IsChecked = true; break;
            case IslandAnchor.TopRight: AnchorTopRight.IsChecked = true; break;
            case IslandAnchor.BottomCentre: AnchorBottom.IsChecked = true; break;
            default: AnchorTopCentre.IsChecked = true; break;
        }

        ShowClock.IsChecked = _settings.IslandShowClock;
        ShowDate.IsChecked = _settings.IslandShowDate;
        ShowBattery.IsChecked = _settings.IslandShowBattery;
        ShowStats.IsChecked = _settings.IslandShowSystemStats;
        ShowMedia.IsChecked = _settings.IslandShowMedia;
        AutoHide.IsChecked = _settings.IslandAutoHide;
        Use24Hour.IsChecked = _settings.IslandUse24Hour;
        ShowSeconds.IsChecked = _settings.IslandShowSeconds;

        _loading = false;
    }

    private void OnChanged()
    {
        if (_loading) return;

        _settings.IslandAnchor =
            AnchorTopLeft.IsChecked == true ? IslandAnchor.TopLeft :
            AnchorTopRight.IsChecked == true ? IslandAnchor.TopRight :
            AnchorBottom.IsChecked == true ? IslandAnchor.BottomCentre :
            IslandAnchor.TopCentre;

        _settings.IslandShowClock = ShowClock.IsChecked == true;
        _settings.IslandShowDate = ShowDate.IsChecked == true;
        _settings.IslandShowBattery = ShowBattery.IsChecked == true;
        _settings.IslandShowSystemStats = ShowStats.IsChecked == true;
        _settings.IslandShowMedia = ShowMedia.IsChecked == true;
        _settings.IslandAutoHide = AutoHide.IsChecked == true;
        _settings.IslandUse24Hour = Use24Hour.IsChecked == true;
        _settings.IslandShowSeconds = ShowSeconds.IsChecked == true;

        _settings.Save();
        _apply();
    }
}
