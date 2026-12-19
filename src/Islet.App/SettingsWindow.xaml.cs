using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Islet.Core;
using Islet.Modules.DynamicIsland;
using Islet.Modules.MenuBar;

namespace Islet.App;

/// <summary>
/// Every setting on one scrollable page, saved the moment it is changed.
///
/// No OK and Cancel. A preferences page with an Apply button makes the user wonder
/// whether anything happened; here the island moves as the dropdown changes, which
/// answers the question without a word of explanation.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly ModuleHost _host;
    private readonly Settings _settings;
    private bool _loading = true;

    public SettingsWindow(ModuleHost host, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(settings);

        _host = host;
        _settings = settings;

        InitializeComponent();

        // WPF draws the client area and Windows draws the frame, so without this a
        // dark window gets a white title bar and looks broken.
        SourceInitialized += (_, _) =>
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            DarkTitleBar.Apply(handle);
            DarkTitleBar.ApplyRoundedCorners(handle);
        };

        Subtitle.Text = "Small, free utilities for Windows. No account, no telemetry, no admin rights.";
        AboutText.Text = $"Version {Updater.Current.ToString(3)}  ·  {WindowsVersion.Describe()}\n" +
                         $"Settings and log: {Log.Directory}";

        BuildModuleList();
        LoadValues();

        _loading = false;

        AnchorTopCentre.Checked += (_, _) => OnChanged();
        AnchorTopLeft.Checked += (_, _) => OnChanged();
        AnchorTopRight.Checked += (_, _) => OnChanged();
        AnchorBottom.Checked += (_, _) => OnChanged();
        ShowClock.Click += (_, _) => OnChanged();
        ShowDate.Click += (_, _) => OnChanged();
        ShowBattery.Click += (_, _) => OnChanged();
        ShowStats.Click += (_, _) => OnChanged();
        ShowMedia.Click += (_, _) => OnChanged();
        AutoHide.Click += (_, _) => OnChanged();
        Use24Hour.Click += (_, _) => OnChanged();
        ShowSeconds.Click += (_, _) => OnChanged();
        foreach (var box in new[]
                 {
                     BarLogo, BarCpu, BarMemory, BarGpu, BarDisk,
                     BarNetwork, BarFans, BarBattery, BarDate, BarClock, Bar24Hour,
                 })
        {
            box.Click += (_, _) => OnChanged();
        }

        BarHeight.ValueChanged += (_, e) =>
        {
            BarHeightValue.Text = ((int)e.NewValue).ToString(CultureInfo.CurrentCulture) + " px";
            OnChanged();
        };

        BarRate.ValueChanged += (_, e) =>
        {
            BarRateValue.Text = RateText(e.NewValue);
            OnChanged();
        };

        GameHighPerformance.Click += (_, _) => OnChanged();
        GameSilence.Click += (_, _) => OnChanged();
        RefreshAppsButton.Click += (_, _) => BuildAppList();
        ShowFans.Click += (_, _) => OnShowFansChanged();
        FanProbeButton.Click += (_, _) => RunFanProbe();
        OpenFanReportButton.Click += (_, _) => OpenFanReport();
        StartAtLogin.Click += (_, _) => OnStartAtLoginChanged();
        CheckUpdates.Click += (_, _) => OnChanged();

        CloseButton.Click += (_, _) => Close();
        OpenLogButton.Click += (_, _) => Shell.Open(Log.Directory);
        CheckNowButton.Click += async (_, _) => await UpdateCheck.RunAsync(this).ConfigureAwait(true);
    }

    private void BuildModuleList()
    {
        foreach (var module in _host.Modules)
        {
            var state = _host.StateOf(module.Id);
            var available = state != ModuleState.Unavailable;

            var check = new CheckBox
            {
                Content = module.Name,
                IsChecked = _host.IsRunning(module.Id),
                IsEnabled = available,
                Margin = new Thickness(0, 0, 0, 2),
            };

            var captured = module;
            check.Click += (_, _) =>
            {
                var on = check.IsChecked == true;
                if (on) _host.Start(captured); else _host.Stop(captured);

                // Reflect what actually happened, not what was asked for: a module
                // that threw on Start must not be left showing a tick.
                check.IsChecked = _host.IsRunning(captured.Id);

                _settings.SetModuleEnabled(captured.Id, check.IsChecked == true);
                Save();
            };

            var hint = new TextBlock
            {
                Text = available ? module.Description : module.UnavailableReason,
                Style = (Style)FindResource("Hint"),
                Margin = new Thickness(26, 2, 0, 14),
            };

            ModuleList.Children.Add(check);
            ModuleList.Children.Add(hint);

            // A module that contributes its own page gets one here. IConfigurableModule
            // and CreateSettingsView() have existed since the host was written and
            // nothing ever called them, so every module's own settings — the text
            // replacement list included — were unreachable from this window.
            if (module is not IConfigurableModule configurable) continue;

            hint.Margin = new Thickness(26, 2, 0, 6);

            var page = new ContentControl
            {
                Margin = new Thickness(26, 0, 0, 14),
                Visibility = Visibility.Collapsed,
            };

            var open = new Button
            {
                Content = "Configure…",
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                Margin = new Thickness(26, 0, 0, 14),
                IsEnabled = available,
            };

            open.Click += (_, _) =>
            {
                // Built on first use: a module's page can be costly to construct and
                // most are never opened in a given run of this window.
                page.Content ??= configurable.CreateSettingsView();

                var shown = page.Visibility == Visibility.Visible;
                page.Visibility = shown ? Visibility.Collapsed : Visibility.Visible;
                open.Content = shown ? "Configure…" : "Hide";
            };

            ModuleList.Children.Add(open);
            ModuleList.Children.Add(page);
        }
    }

    private void LoadValues()
    {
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

        GameHighPerformance.IsChecked = _settings.GameModeHighPerformance;
        GameSilence.IsChecked = _settings.GameModeSilenceNotifications;
        StartAtLogin.IsChecked = StartupShortcut.IsEnabled;
        CheckUpdates.IsChecked = _settings.CheckForUpdates;

        ShowFans.IsChecked = _settings.ShowFans && Sensors.IsRunning;
        if (_settings.ShowFans && !Sensors.IsRunning)
            ShowFanStatus("The helper is not running. Tick the box to start it.");

        BuildAppList();

        if (FanProbe.HasReport)
        {
            ShowFanResult(Summarise(FanProbe.ReadReport()));
            OpenFanReportButton.Visibility = Visibility.Visible;
        }
    }

    /// <summary>
    /// Lists what is running now, ticking anything already chosen. Apps come and go,
    /// so a saved name that is not running stays in the list and stays ticked —
    /// forgetting the choice because the app happens to be closed would be worse.
    /// </summary>
    private void BuildAppList()
    {
        AppsToClose.Children.Clear();

        var chosen = new HashSet<string>(_settings.GameModeAppsToClose, StringComparer.OrdinalIgnoreCase);
        var names = new SortedSet<string>(GameMode.RunningApps(), StringComparer.OrdinalIgnoreCase);
        foreach (var saved in chosen) names.Add(saved);

        if (names.Count == 0)
        {
            AppsToClose.Children.Add(new TextBlock
            {
                Text = "Nothing with a window is running.",
                Foreground = System.Windows.Media.Brushes.Gray,
                FontSize = 11.5,
            });
            return;
        }

        foreach (var name in names)
        {
            var box = new CheckBox
            {
                Content = name,
                IsChecked = chosen.Contains(name),
                Margin = new Thickness(0, 3, 0, 3),
                Tag = name,
            };
            box.Click += (_, _) => OnAppsChanged();
            AppsToClose.Children.Add(box);
        }
    }

    /// <summary>
    /// Starting the helper raises a UAC prompt, so this is driven by the tick
    /// rather than happening quietly at startup. If the user declines, the tick
    /// goes back to off — leaving it on would claim a feature that is not there.
    /// </summary>
    private void OnShowFansChanged()
    {
        if (_loading) return;

        if (ShowFans.IsChecked == true)
        {
            if (Sensors.Start())
            {
                _settings.ShowFans = true;
                ShowFanStatus("Helper running. Fan speeds will appear in the island.");
            }
            else
            {
                ShowFans.IsChecked = false;
                _settings.ShowFans = false;
                ShowFanStatus(Sensors.LastError ?? "The helper could not be started.");
            }
        }
        else
        {
            Sensors.Stop();
            _settings.ShowFans = false;
            ShowFanStatus("Helper stopped.");
        }

        Save();
    }

    private void ShowFanStatus(string text)
    {
        FanStatus.Text = text;
        FanStatus.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// Runs the elevated probe and shows the headline. The probe exits on its own,
    /// so rather than wait on it, this polls briefly for the report it writes —
    /// the user may be looking at a UAC prompt for most of that time.
    /// </summary>
    private async void RunFanProbe()
    {
        var before = File.Exists(FanProbe.ReportPath)
            ? File.GetLastWriteTimeUtc(FanProbe.ReportPath)
            : DateTime.MinValue;

        var (started, error) = FanProbe.Run();
        if (!started)
        {
            ShowFanResult(error ?? "The probe did not start.");
            return;
        }

        FanProbeButton.IsEnabled = false;
        ShowFanResult("Reading…");

        try
        {
            for (var i = 0; i < 40; i++)
            {
                await Task.Delay(500).ConfigureAwait(true);
                if (File.Exists(FanProbe.ReportPath) &&
                    File.GetLastWriteTimeUtc(FanProbe.ReportPath) > before)
                {
                    ShowFanResult(Summarise(FanProbe.ReadReport()));
                    OpenFanReportButton.Visibility = Visibility.Visible;
                    return;
                }
            }

            ShowFanResult("No report appeared. The administrator prompt may have been declined.");
        }
        finally
        {
            FanProbeButton.IsEnabled = true;
        }
    }

    /// <summary>
    /// The report is long and written for a human reading a file. This pulls out
    /// the few lines worth putting in a settings panel.
    /// </summary>
    private static string Summarise(string? report)
    {
        if (string.IsNullOrWhiteSpace(report)) return "The report could not be read.";

        var lines = report.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.TrimEnd())
            .ToList();

        var interesting = lines
            .Where(l => l.Contains("Product", StringComparison.Ordinal)
                        || l.Contains("°C", StringComparison.Ordinal)
                        || l.Contains("revolutions per minute", StringComparison.Ordinal)
                        || l.Contains("no instances", StringComparison.Ordinal)
                        || l.Contains("refused", StringComparison.Ordinal))
            .Select(l => l.Trim())
            .Take(8)
            .ToList();

        return interesting.Count > 0
            ? string.Join(Environment.NewLine, interesting)
            : "The probe ran. Open the full report to see what it found.";
    }

    private void ShowFanResult(string text)
    {
        FanResult.Text = text;
        FanResultBox.Visibility = Visibility.Visible;
    }

    private static void OpenFanReport()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(FanProbe.ReportPath)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Log.Write($"Could not open the fan report: {ex.Message}");
        }
    }

    private void OnAppsChanged()
    {
        if (_loading) return;

        _settings.GameModeAppsToClose = [.. AppsToClose.Children.OfType<CheckBox>()
            .Where(b => b.IsChecked == true)
            .Select(b => (string)b.Tag)];

        Save();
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

        _settings.GameModeHighPerformance = GameHighPerformance.IsChecked == true;
        _settings.GameModeSilenceNotifications = GameSilence.IsChecked == true;
        _settings.CheckForUpdates = CheckUpdates.IsChecked == true;

        Save();

        foreach (var module in _host.Modules)
        {
            if (module is DynamicIslandModule island) island.ApplySettings();
            if (module is MenuBarModule bar) bar.ApplySettings();
        }
    }


    /// <summary>"every second" reads better than "1 s" for the common case.</summary>
    private static string RateText(double seconds) =>
        (int)seconds == 1
            ? "every second"
            : "every " + ((int)seconds).ToString(CultureInfo.CurrentCulture) + " seconds";
    private void OnStartAtLoginChanged()
    {
        if (_loading) return;

        var wanted = StartAtLogin.IsChecked == true;
        var ok = wanted ? StartupShortcut.Enable() : StartupShortcut.Disable();

        if (!ok)
        {
            System.Windows.MessageBox.Show(
                "Islet could not change the shortcut in your Startup folder. The log has the details.",
                "Islet", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        // Again: the file on disk decides, not the tick box.
        StartAtLogin.IsChecked = StartupShortcut.IsEnabled;
        _settings.StartAtLogin = StartupShortcut.IsEnabled;
        Save();
    }

    private void Save()
    {
        _settings.Save();
        SavedNote.Text = "Saved";
    }
}
