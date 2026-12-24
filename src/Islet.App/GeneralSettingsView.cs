// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.App;

/// <summary>
/// Islet's own settings, as opposed to any one module's: whether it starts with
/// Windows, whether it looks for updates, the fan helper, and where the log lives.
///
/// Anything that belongs to a feature lives on that feature's page instead. The old
/// single settings window put the island's clock format, the menu bar's readouts and
/// the game-mode app list on one 340-line scroll, which is how a settings page ends
/// up being something people dread opening.
/// </summary>
public sealed class GeneralSettingsView : UserControl
{
    private readonly Settings _settings;
    private readonly CheckBox _startAtLogin;
    private readonly CheckBox _checkUpdates;
    private readonly CheckBox _showFans;
    private readonly CheckBox _hardwareRendering;
    private readonly TextBlock _fanNote;
    private readonly Button _probeButton;
    private readonly Border _probeResultBox;
    private readonly TextBlock _probeResult;
    private readonly Button _openReportButton;
    private readonly RadioButton _themeSystem;
    private readonly RadioButton _themeDark;
    private readonly RadioButton _themeLight;
    private bool _loading = true;

    public GeneralSettingsView(Settings settings, ModuleHost host)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;

        // The same width and the same switches as every module's page.
        var stack = new StackPanel();
        SettingRows.Use(stack);

        _startAtLogin = Check("Start Islet when I sign in",
            "A shortcut in your Startup folder — nothing is written to the registry.");
        _startAtLogin.Checked += (_, _) => OnStartAtLoginChanged();
        _startAtLogin.Unchecked += (_, _) => OnStartAtLoginChanged();

        _checkUpdates = Check("Look for new versions",
            "Asks GitHub, once a day, whether a newer release exists, and sends nothing about "
            + "you or this machine. Nothing is ever downloaded without you pressing the button below.",
            "It is the only network request Islet makes on its own. It is never made on a "
            + "metered connection, and it is off until you switch it on.");
        _checkUpdates.Checked += (_, _) => Save();
        _checkUpdates.Unchecked += (_, _) => Save();

        // The card below the tick-box, rather than a button hidden in ABOUT. An update
        // is a thing you do, not a thing you configure.
        var updateCard = UpdateCheck.Controller is { } updates
            ? (UIElement)new UpdateCardView(updates)
            : new TextBlock
            {
                Text = "The updater is not available in this session.",
                Style = (Style)Application.Current.FindResource("Hint"),
            };

        stack.Children.Add(Card("STARTUP AND UPDATES", _startAtLogin, _checkUpdates, updateCard));

        // Goes round by the same door as a restore: App.OnExit starts Islet again once
        // everything has been put down.
        stack.Children.Add(Card("LANGUAGE", new LanguagePicker(static () =>
        {
            BackupView.RestartWanted = true;
            Application.Current.Shutdown();
        })));

        _showFans = Check("Read fan speeds",
            "Fan speeds live behind the BIOS, which needs administrator.",
            "Islet itself stays unelevated: a separate helper does the asking, only ever "
            + "reads, and exits when Islet does.");
        _showFans.Checked += (_, _) => OnShowFansChanged();
        _showFans.Unchecked += (_, _) => OnShowFansChanged();
        _fanNote = new TextBlock
        {
            Style = (Style)Application.Current.FindResource("Hint"),
            Margin = new Thickness(0, 12, 0, 0),
        };

        _probeButton = new Button
        {
            Content = "Run the one-off probe (asks for administrator)",
            Style = (Style)Application.Current.FindResource("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 16, 0, 0),
        };
        _probeButton.Click += (_, _) => RunFanProbe();

        _probeResult = new TextBlock
        {
            Style = (Style)Application.Current.FindResource("Hint"),
            Margin = new Thickness(0),
            FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"),
        };
        _probeResultBox = new Border
        {
            CornerRadius = new CornerRadius(7),
            BorderThickness = new Thickness(2),
            Padding = new Thickness(12, 12, 12, 12),
            Margin = new Thickness(0, 12, 0, 0),
            Visibility = Visibility.Collapsed,
            Child = _probeResult,
        };
        // Resource references, not brushes: the palette is exchanged under the app
        // when the theme changes, and a brush read once would not hear about it.
        _probeResultBox.SetResourceReference(Border.BackgroundProperty, "Sunken");
        _probeResultBox.SetResourceReference(Border.BorderBrushProperty, "Line");

        _openReportButton = new Button
        {
            Content = "Open the full report",
            Style = (Style)Application.Current.FindResource("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 12, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        _openReportButton.Click += (_, _) => OpenFanReport();

        _hardwareRendering = Check("Draw with the graphics card",
            "Off by default, and off is usually faster. Worth trying if Islet feels sluggish "
            + "on yours. Takes effect next start.",
            "Most of Islet's windows are see-through, and Windows draws those on the processor "
            + "whatever this says — so switching it on loads the graphics driver for windows "
            + "that never use it. Measured on the laptop Islet is written on: 90 MB and 1.8% of "
            + "a core on, against 57 MB and 0.9% off.");
        _hardwareRendering.IsChecked = settings.UseHardwareRendering;
        RoutedEventHandler hardwareRenderingChanged = (_, _) =>
        {
            _settings.UseHardwareRendering = _hardwareRendering.IsChecked == true;
            _settings.Save();
        };
        _hardwareRendering.Checked += hardwareRenderingChanged;
        _hardwareRendering.Unchecked += hardwareRenderingChanged;
        stack.Children.Add(Card("DRAWING", _hardwareRendering));

        // Three states rather than a switch: "follow Windows" is a different thing
        // from "dark", and a two-position control cannot say which of the two you
        // meant when the two happen to agree.
        _themeSystem = Segment("Follow Windows");
        _themeDark = Segment("Always dark");
        _themeLight = Segment("Always light");
        _themeSystem.Checked += (_, _) => OnThemeChosen(ThemeMode.System);
        _themeDark.Checked += (_, _) => OnThemeChosen(ThemeMode.Dark);
        _themeLight.Checked += (_, _) => OnThemeChosen(ThemeMode.Light);

        var themeRow = new StackPanel { Orientation = Orientation.Horizontal };
        themeRow.Children.Add(_themeSystem);
        themeRow.Children.Add(_themeDark);
        themeRow.Children.Add(_themeLight);

        var themeTrack = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(4),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = themeRow,
        };
        themeTrack.SetResourceReference(Border.BackgroundProperty, "Sunken");

        stack.Children.Add(Card("APPEARANCE", themeTrack,
            new TextBlock
            {
                Text = "Islet repaints as soon as you choose, and following Windows means "
                     + "following it live \u2014 switch the system theme and the island, the "
                     + "panels and this window all change without a restart.",
                Style = (Style)Application.Current.FindResource("Hint"),
                Margin = new Thickness(0, 12, 0, 0),
            }));

        stack.Children.Add(Card("SENSORS", _showFans, _fanNote,
            _probeButton, _probeResultBox, _openReportButton));

        var logButton = new Button
        {
            Content = "Open the log folder",
            Style = (Style)Application.Current.FindResource("GhostButton"),
            Margin = new Thickness(0, 0, 8, 0),
        };
        logButton.Click += (_, _) => Shell.Open(Log.Directory);

        // "Check for updates" used to live here as well. It has moved up to the update
        // card, which is the only place that can show what is happening; two buttons
        // that start the same thing and disagree about its state is a bug waiting.
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        buttons.Children.Add(logButton);

        stack.Children.Add(new BackupView(host));

        stack.Children.Add(Card("ABOUT",
            new TextBlock
            {
                Text = $"Islet {Updater.Current.ToString(3)} — free and open source under the MIT "
                     + $"licence. The downloads are not code-signed: Islet has no signing "
                     + $"certificate, so Windows will warn about an unknown publisher. "
                     + $"Running on {WindowsVersion.Describe()}.",
                Style = (Style)Application.Current.FindResource("Hint"),
                Margin = new Thickness(0, 0, 0, 4),
            },
            buttons));

        Content = new ScrollViewer
        {
            Focusable = false,
            Content = ModulePage.Column(stack, ModulePage.Widest),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 12, 0),
        };

        Load();
    }

    private void OnThemeChosen(ThemeMode mode)
    {
        if (_loading) return;
        Theme.Mode = mode;
    }

    private static RadioButton Segment(string text) => new()
    {
        Content = text,
        GroupName = "Appearance",
        Style = (Style)Application.Current.FindResource("Segment"),
    };

    private void Load()
    {
        _loading = true;
        // The shortcut on disk is the truth, not the settings file: if someone deletes
        // it from the Startup folder, the tick must follow.
        _startAtLogin.IsChecked = StartupShortcut.IsEnabled;
        _checkUpdates.IsChecked = _settings.CheckForUpdates;
        _showFans.IsChecked = Sensors.IsRunning;
        _themeSystem.IsChecked = Theme.Mode == ThemeMode.System;
        _themeDark.IsChecked = Theme.Mode == ThemeMode.Dark;
        _themeLight.IsChecked = Theme.Mode == ThemeMode.Light;
        _loading = false;
        UpdateFanNote();

        if (FanProbe.HasReport)
        {
            ShowProbeResult(Summarise(FanProbe.ReadReport()));
            _openReportButton.Visibility = Visibility.Visible;
        }
    }

    private void OnStartAtLoginChanged()
    {
        if (_loading) return;
        var wanted = _startAtLogin.IsChecked == true;
        var ok = wanted ? StartupShortcut.Enable() : StartupShortcut.Disable();
        if (!ok) Correct(_startAtLogin, StartupShortcut.IsEnabled);
        _settings.StartAtLogin = StartupShortcut.IsEnabled;
        _settings.Save();
    }

    /// <summary>Shows what really happened, without that counting as another press.</summary>
    private void Correct(CheckBox box, bool on)
    {
        _loading = true;
        box.IsChecked = on;
        _loading = false;
    }

    private void OnShowFansChanged()
    {
        if (_loading) return;

        if (_showFans.IsChecked == true)
        {
            if (!Sensors.Start()) Correct(_showFans, on: false);
        }
        else
        {
            Sensors.Stop();
        }

        _settings.ShowFans = Sensors.IsRunning;
        _settings.Save();
        UpdateFanNote();
    }

    private void UpdateFanNote() =>
        _fanNote.Text = Sensors.IsRunning
            ? "The helper is running."
            : Sensors.Declined
                ? "Left unelevated, so fan speeds stay unavailable."
                : Sensors.LastError ?? "";

    /// <summary>
    /// Runs the one-off probe, which asks for administrator, reads what the board
    /// offers, writes a report and exits. It never writes to the BIOS.
    /// </summary>
    private async void RunFanProbe()
    {
        var before = File.Exists(FanProbe.ReportPath)
            ? File.GetLastWriteTimeUtc(FanProbe.ReportPath)
            : DateTime.MinValue;

        var (started, error) = FanProbe.Run();
        if (!started)
        {
            ShowProbeResult(error ?? "The probe did not start.");
            return;
        }

        _probeButton.IsEnabled = false;
        ShowProbeResult("Reading…");

        try
        {
            for (var i = 0; i < 40; i++)
            {
                await Task.Delay(500).ConfigureAwait(true);
                if (File.Exists(FanProbe.ReportPath) &&
                    File.GetLastWriteTimeUtc(FanProbe.ReportPath) > before)
                {
                    ShowProbeResult(Summarise(FanProbe.ReadReport()));
                    _openReportButton.Visibility = Visibility.Visible;
                    return;
                }
            }

            ShowProbeResult("No report appeared. The administrator prompt may have been declined.");
        }
        finally
        {
            _probeButton.IsEnabled = true;
        }
    }

    /// <summary>
    /// The report is long and written for a human reading a file. This pulls out
    /// the few lines worth putting on a settings page.
    /// </summary>
    private static string Summarise(string? report)
    {
        if (string.IsNullOrWhiteSpace(report)) return "The report could not be read.";

        var interesting = report.Split('\n', StringSplitOptions.RemoveEmptyEntries)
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

    private void ShowProbeResult(string text)
    {
        _probeResult.Text = text;
        _probeResultBox.Visibility = Visibility.Visible;
    }

    private static void OpenFanReport()
    {
        try
        {
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(FanProbe.ReportPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Write($"Could not open the fan report: {ex.Message}");
        }
    }

    private void Save()
    {
        if (_loading) return;
        _settings.CheckForUpdates = _checkUpdates.IsChecked == true;
        _settings.Save();
    }

    /// <param name="more">The reasons, folded away until somebody asks for them.</param>
    private static CheckBox Check(string text, string hint, string? more = null) =>
        new() { Content = text, Tag = new Explained(hint, more) };

    private sealed record Explained(string Hint, string? More);

    private static Border Card(string heading, params UIElement[] children)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = heading,
            Style = (Style)Application.Current.FindResource("Heading"),
        });

        foreach (var child in children)
        {
            stack.Children.Add(child);

            // A check box carries its explanation in Tag so the caller can write the
            // two together; it is rendered here so every hint sits the same distance
            // under the thing it explains.
            if (child is CheckBox { Tag: Explained words, Content: string about })
            {
                var last = ReferenceEquals(child, children[^1]);
                stack.Children.Add(new TextBlock
                {
                    Text = words.Hint,
                    Style = (Style)Application.Current.FindResource("Hint"),
                    Margin = new Thickness(0, 0, 0, words.More is null && !last ? 16 : 0),
                });
                if (words.More is null) continue;

                var more = Look.More(char.ToLower(about[0], System.Globalization.CultureInfo.CurrentCulture) + about[1..], words.More);
                more.Margin = new Thickness(0, 4, 0, last ? 0 : 12);
                stack.Children.Add(more);
            }
        }

        return new Border
        {
            Style = (Style)Application.Current.FindResource("Card"),
            Child = stack,
        };
    }
}
