// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.Alerts;

/// <summary>
/// The alerts page: every rule with its switch, its threshold and its duration,
/// plus what has fired since Islet started.
///
/// Saved and applied as you change them, with no Apply button — the same as the
/// menu bar's page. Changing a rule drops every streak, because a half-finished
/// five minutes measured against the old threshold means nothing against the new one.
/// </summary>
public partial class AlertsSettingsView : UserControl
{
    /// <summary>One row of the history list, formatted for reading.</summary>
    internal sealed record HistoryRow(string Headline, string Detail)
    {
        /// <summary>
        /// The row in words. Without it the row has no name of its own and WPF
        /// announces the record's ToString — "HistoryRow { Headline = ...,
        /// Detail = ... }" — which is a C# declaration read out loud, braces
        /// and equals signs and all.
        /// </summary>
        /// <remarks>
        /// Public, and it has to be: a WPF binding cannot see an internal
        /// property and does not say so — it resolves to nothing. That is how
        /// the window switcher's subtitle line came to be blank for its whole
        /// life. The record itself can stay internal; the member cannot.
        /// </remarks>
        public string Spoken => Detail.Length == 0 ? Headline : $"{Headline}. {Detail}";
    }

    private readonly AlertsModule _module;
    private bool _loading = true;

    internal AlertsSettingsView(AlertsModule module)
    {
        _module = module;

        InitializeComponent();

        Load();
        ShowHistory();

        // A sweep when the page opens rather than whatever the last tick left: the
        // module only looks once a minute, and this is the one moment someone is
        // actually reading the list.
        _module.RefreshAccessories();
        ShowAccessories();

        SinkWarning.Visibility = AlertNotifier.IsAttached ? Visibility.Collapsed : Visibility.Visible;

        TestButton.Click += (_, _) => _module.SendTestAlert();

        foreach (var box in new[] { CpuOn, TempOn, MemOn, DiskOn, BatteryOn, AccessoryOn, AccessoryPhones })
        {
            box.Checked += (_, _) => OnChanged();
            box.Unchecked += (_, _) => OnChanged();
        }

        Wire(CpuThreshold, CpuThresholdValue, Percent);
        Wire(TempThreshold, TempThresholdValue, Degrees);
        Wire(MemThreshold, MemThresholdValue, Percent);
        Wire(DiskThreshold, DiskThresholdValue, Gigabytes);
        Wire(BatteryThreshold, BatteryThresholdValue, Percent);
        Wire(AccessoryThreshold, AccessoryThresholdValue, Percent);

        Wire(CpuMinutes, CpuMinutesValue, Minutes);
        Wire(TempMinutes, TempMinutesValue, Minutes);
        Wire(MemMinutes, MemMinutesValue, Minutes);
        Wire(DiskMinutes, DiskMinutesValue, Minutes);
        Wire(BatteryMinutes, BatteryMinutesValue, Minutes);
        Wire(AccessoryMinutes, AccessoryMinutesValue, Minutes);

        // A sweep is about six milliseconds, so looking again on demand is free.
        AccessoryRefresh.Click += (_, _) =>
        {
            _module.RefreshAccessories();
            ShowAccessories();
        };

        Loaded += (_, _) => _module.HistoryChanged += OnHistoryChanged;
        Unloaded += (_, _) => _module.HistoryChanged -= OnHistoryChanged;
    }

    private void Wire(Slider slider, TextBlock label, Func<double, string> format)
    {
        slider.ValueChanged += (_, _) =>
        {
            label.Text = format(slider.Value);
            OnChanged();
        };
    }

    /// <summary>The module raises this on its own thread's dispatcher, which is this one.</summary>
    private void OnHistoryChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(new Action(ShowHistory));

    private void Load()
    {
        _loading = true;

        var rules = _module.Options.Rules;

        Fill(CpuOn, CpuThreshold, CpuThresholdValue, CpuMinutes, CpuMinutesValue, rules.Processor, Percent);
        Fill(TempOn, TempThreshold, TempThresholdValue, TempMinutes, TempMinutesValue, rules.Temperature, Degrees);
        Fill(MemOn, MemThreshold, MemThresholdValue, MemMinutes, MemMinutesValue, rules.Memory, Percent);
        Fill(DiskOn, DiskThreshold, DiskThresholdValue, DiskMinutes, DiskMinutesValue, rules.DiskSpace, Gigabytes);
        Fill(BatteryOn, BatteryThreshold, BatteryThresholdValue, BatteryMinutes, BatteryMinutesValue, rules.Battery, Percent);
        Fill(AccessoryOn, AccessoryThreshold, AccessoryThresholdValue, AccessoryMinutes, AccessoryMinutesValue, rules.Accessory, Percent);
        AccessoryPhones.IsChecked = rules.AccessoryIncludePhones;

        _loading = false;
    }

    private static void Fill(
        CheckBox box,
        Slider threshold, TextBlock thresholdLabel,
        Slider minutes, TextBlock minutesLabel,
        RuleSetting rule,
        Func<double, string> format)
    {
        box.IsChecked = rule.Enabled;

        // A threshold outside the slider's range can only have come from a
        // hand-edited settings file. The engine honours it as written, but this page
        // can only show what its control can represent, so it is clamped here — and
        // the next edit on this page writes the clamped value back. The ranges are
        // deliberately narrow: "tell me when the processor is above 10%" is a
        // setting nobody wants, and offering it would be the page's fault, not the
        // user's. Use the test button below to prove notifications work.
        threshold.Value = Math.Clamp(rule.Threshold, threshold.Minimum, threshold.Maximum);
        thresholdLabel.Text = format(threshold.Value);

        // Durations are stored in seconds and edited in minutes: a rule measured in
        // seconds would be a rule that fires on spikes, which is the thing this
        // module exists not to do.
        minutes.Value = Math.Clamp(rule.SustainSeconds / 60.0, minutes.Minimum, minutes.Maximum);
        minutesLabel.Text = Minutes(minutes.Value);
    }

    private void OnChanged()
    {
        if (_loading) return;

        var rules = _module.Options.Rules;

        Read(CpuOn, CpuThreshold, CpuMinutes, rules.Processor);
        Read(TempOn, TempThreshold, TempMinutes, rules.Temperature);
        Read(MemOn, MemThreshold, MemMinutes, rules.Memory);
        Read(DiskOn, DiskThreshold, DiskMinutes, rules.DiskSpace);
        Read(BatteryOn, BatteryThreshold, BatteryMinutes, rules.Battery);
        Read(AccessoryOn, AccessoryThreshold, AccessoryMinutes, rules.Accessory);
        rules.AccessoryIncludePhones = AccessoryPhones.IsChecked == true;

        // Saves the file and restarts the sampling timer against the new rules.
        _module.Apply();

        // The list says which devices would be warned about, so it changes when the
        // phone switch does.
        ShowAccessories();
    }

    private static void Read(CheckBox box, Slider threshold, Slider minutes, RuleSetting rule)
    {
        rule.Enabled = box.IsChecked == true;
        rule.Threshold = Math.Round(threshold.Value);
        rule.SustainSeconds = (int)Math.Round(minutes.Value * 60);
    }

    private void ShowHistory()
    {
        var rows = _module.History
            .Select(a => new HistoryRow(
                a.At.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture) + "  ·  " + a.Title,
                a.Message))
            .ToList();

        HistoryList.ItemsSource = rows;
        HistoryEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// What the sweep found, so that "is Islet seeing my mouse at all" is answered
    /// on the page instead of guessed at.
    ///
    /// The distinction this list exists to draw is between a device that says 8% and
    /// a device that says nothing. Both are shown; only the first can ever produce
    /// an alert, and saying so here is cheaper than a support question. The list is
    /// built from the last sweep and is never written to disk — see the note on
    /// privacy in AccessoryBattery.
    /// </summary>
    private void ShowAccessories()
    {
        var rules = _module.Options.Rules;

        var rows = _module.Accessories
            .Select(a => new HistoryRow(
                a.Name,
                Describe(a, rules)))
            .ToList();

        AccessoryList.ItemsSource = rows;
        AccessoryEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string Describe(Accessory accessory, RuleSet rules)
    {
        var kind = AccessoryBattery.LabelFor(accessory.Kind);

        if (accessory.Percent is not { } percent)
        {
            return kind + " · does not report a level, so it cannot be warned about";
        }

        var reading = percent.ToString(CultureInfo.CurrentCulture) + "%";

        if (accessory.Kind == AccessoryKind.Phone && !rules.AccessoryIncludePhones)
        {
            return $"{kind} · {reading} · not warned about, because phones are switched off above";
        }

        return $"{kind} · {reading}";
    }

    private static string Percent(double value) =>
        Math.Round(value).ToString("0", CultureInfo.CurrentCulture) + "%";

    private static string Degrees(double value) =>
        Math.Round(value).ToString("0", CultureInfo.CurrentCulture) + " °C";

    private static string Gigabytes(double value) =>
        Math.Round(value).ToString("0", CultureInfo.CurrentCulture) + " GB free";

    private static string Minutes(double value)
    {
        var minutes = (int)Math.Round(value);
        return minutes == 1
            ? "for a minute"
            : "for " + minutes.ToString(CultureInfo.CurrentCulture) + " minutes";
    }
}
