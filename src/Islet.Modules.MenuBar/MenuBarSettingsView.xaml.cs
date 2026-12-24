// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.MenuBar;

/// <summary>
/// The menu bar's own settings. Saved and applied as they change, with no Apply
/// button: the bar is on screen while you are editing it, so the result is visible.
///
/// The readout rows are built in code rather than written out in the XAML. There
/// are sixteen of them, each with the same four controls, and every one would
/// otherwise be eight lines of markup kept in step with the enum by hand. Built
/// from <see cref="ReadoutKind"/> they cannot drift: a readout added to the enum
/// turns up here with its defaults and no further work.
/// </summary>
public partial class MenuBarSettingsView : UserControl
{
    private readonly Settings _settings;
    private readonly MenuBarOptions _options;
    private readonly Action _apply;
    private readonly List<Row> _rows = [];
    private bool _loading = true;
    private bool _watchingDisplays;

    private sealed class Row
    {
        public required ReadoutKind Kind { get; init; }
        public required CheckBox Enabled { get; init; }
        public required ComboBox Show { get; init; }
        public required TextBox Medium { get; init; }
        public required TextBox High { get; init; }
    }

    internal MenuBarSettingsView(Settings settings, Action apply)
    {
        _settings = settings;
        _apply = apply;
        _options = MenuBarOptions.Load(settings);

        InitializeComponent();

        BuildRows();
        Load();

        DisplayPicker.SelectionChanged += OnDisplayChanged;

        // A monitor plugged in with this page open should turn up in the list.
        Loaded += OnViewLoaded;
        Unloaded += OnViewUnloaded;

        foreach (var box in new[] { BarLogo, BarLabels, BarSplit, Bar24Hour })
        {
            box.Checked += (_, _) => OnChanged();
            box.Unchecked += (_, _) => OnChanged();
        }

        foreach (var radio in new[] { Rate1, Rate2, Rate5, Rate10 })
        {
            radio.Checked += (_, _) => OnChanged();
        }

        TempUnit.SelectionChanged += (_, _) => OnChanged();
        NetUnit.SelectionChanged += (_, _) => OnChanged();
        MemoryBasisPicker.SelectionChanged += (_, _) => OnChanged();

        BarHeight.ValueChanged += (_, _) =>
        {
            BarHeightValue.Text = Pixels(BarHeight.Value);
            OnChanged();
        };

        BarSpacing.ValueChanged += (_, _) =>
        {
            BarSpacingValue.Text = Pixels(BarSpacing.Value);
            OnChanged();
        };

        BarWidth.ValueChanged += (_, _) =>
        {
            BarWidthValue.Text = Pixels(BarWidth.Value);
            OnChanged();
        };

        NetScale.ValueChanged += (_, _) =>
        {
            NetScaleValue.Text = NetScaleText(NetScale.Value);
            OnChanged();
        };

        DiskScale.ValueChanged += (_, _) =>
        {
            DiskScaleValue.Text = DiskScaleText(DiskScale.Value);
            OnChanged();
        };
    }

    // ------------------------------------------------------------------
    // The readout rows
    // ------------------------------------------------------------------

    /// <summary>What each readout is called on this page.</summary>
    private static string NameOf(ReadoutKind kind) => kind switch
    {
        ReadoutKind.Cpu => "CPU load",
        ReadoutKind.CpuTemp => "CPU temperature",
        ReadoutKind.Gpu => "GPU load",
        ReadoutKind.GpuTemp => "GPU temperature",
        ReadoutKind.Memory => "Memory",
        ReadoutKind.Disk => "Disk usage",
        ReadoutKind.DiskIo => "Disk read and write",
        ReadoutKind.Network => "Network",
        ReadoutKind.Fan => "Fan speed",
        ReadoutKind.Power => "Power draw",
        ReadoutKind.Battery => "Battery",
        ReadoutKind.BatteryTime => "Battery time remaining",
        ReadoutKind.BatteryTemp => "Battery temperature",
        ReadoutKind.Peripheral => "Peripheral battery",
        ReadoutKind.Devices => "Bluetooth devices",
        ReadoutKind.Usb => "USB devices",
        ReadoutKind.Date => "Date",
        ReadoutKind.Clock => "Clock",
        _ => kind.ToString(),
    };

    /// <summary>The unit the two thresholds are written in.</summary>
    private static string UnitOf(ReadoutKind kind) => kind switch
    {
        ReadoutKind.CpuTemp or ReadoutKind.GpuTemp or ReadoutKind.BatteryTemp => "°C",
        ReadoutKind.Network or ReadoutKind.DiskIo => "MB/s",
        ReadoutKind.Fan => "rpm",
        ReadoutKind.Power => "W",
        ReadoutKind.BatteryTime => "minutes",
        ReadoutKind.Devices or ReadoutKind.Usb => "devices",
        ReadoutKind.Date or ReadoutKind.Clock => "",
        _ => "%",
    };

    /// <summary>
    /// The same unit, said rather than printed. A screen reader announces a
    /// threshold box as its contents and nothing else, so "70" arrives meaning
    /// nothing while "70, degrees Celsius" arrives meaning what it says. The
    /// symbols printed in the column beside the boxes are read out as a degree
    /// sign and a slash, or skipped altogether; these are the words for them.
    /// </summary>
    private static string SpokenUnitOf(ReadoutKind kind) => UnitOf(kind) switch
    {
        "°C" => "degrees Celsius",
        "MB/s" => "megabytes per second",
        "rpm" => "revolutions per minute",
        "W" => "watts",
        "%" => "percent",
        var printed => printed,
    };

    /// <summary>
    /// What a threshold box in a readout's row is called when it is announced.
    /// Every row holds the same three nameless controls, so the readout's own
    /// name has to be in each of them: eighteen boxes all called "amber
    /// threshold" tell somebody tabbing through them nothing about which row
    /// they have arrived at, and the number in the box means nothing without
    /// its unit.
    /// </summary>
    private static string ThresholdName(ReadoutKind kind, string band)
    {
        var unit = SpokenUnitOf(kind);
        var name = $"{band} threshold for {NameOf(kind)}";

        return unit.Length > 0 ? $"{name}, {unit}" : name;
    }

    /// <summary>
    /// Where a readout comes from, and what stops it working. This is the part
    /// that keeps the page honest: somebody who ticks "battery temperature" and
    /// sees nothing deserves to know the firmware refused, rather than to
    /// conclude that Islet is broken.
    /// </summary>
    private static string NoteOf(ReadoutKind kind) => kind switch
    {
        ReadoutKind.CpuTemp => "ACPI thermal zone, read without administrator. Present on most machines.",
        ReadoutKind.Gpu or ReadoutKind.GpuTemp => "From nvidia-smi. Nothing to show on an AMD or Intel-only machine.",
        ReadoutKind.Fan => MachineQuestions.FanSpeedIsReliableHere
            ? "Needs Islet's elevated sensor helper, which asks once for administrator."
            : "This laptop's fan reading does not follow its fans, so it stays off the bar.",
        ReadoutKind.Power => "Measured at the battery, so there is nothing to measure on mains with a full battery.",
        ReadoutKind.BatteryTime => "Windows' own estimate. Absent while charging and for a while after plugging in.",
        ReadoutKind.BatteryTemp => "Few laptops implement this. Where one does not, the readout stays off the bar.",
        ReadoutKind.Peripheral => "The emptiest Bluetooth peripheral that reports a battery level.",
        ReadoutKind.Devices => "How many Bluetooth devices are connected right now.",
        ReadoutKind.Disk => "One item per fixed drive. A drive that stops answering leaves the bar rather than reading zero.",
        ReadoutKind.DiskIo => "Read and write throughput per drive, from the volume's own performance counters.",
        ReadoutKind.Usb => "Physical USB devices attached, hubs and interfaces excluded. Hover the readout for the list.",
        ReadoutKind.Memory => "Which number this is depends on the Memory choice under Units.",
        _ => "",
    };

    private void BuildRows()
    {
        foreach (var kind in Readouts.Offered)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(196) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var note = NoteOf(kind);

            var enabled = new CheckBox
            {
                Content = NameOf(kind),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = note.Length > 0 ? note : null,
            };

            var show = new ComboBox
            {
                Width = 92,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
            };

            show.Items.Add("Value");
            show.Items.Add("Bar");
            show.Items.Add("Both");

            var medium = ThresholdBox();
            var high = ThresholdBox();

            // The tick box is announced by its own content, which is the readout's
            // name; the other three have nothing to be announced by, and are told
            // here which row they belong to.
            AutomationProperties.SetName(show, $"How {NameOf(kind)} is shown");
            AutomationProperties.SetName(medium, ThresholdName(kind, "Amber"));
            AutomationProperties.SetName(high, ThresholdName(kind, "Red"));

            if (note.Length > 0) AutomationProperties.SetHelpText(enabled, note);

            var unit = new TextBlock
            {
                Text = UnitOf(kind),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
                FontSize = TypeScale.Caption,
                Opacity = 0.65,
            };

            // The clock and the date are text, not measurements: there is nothing
            // to draw a bar against and nothing to go amber about.
            if (kind is ReadoutKind.Date or ReadoutKind.Clock)
            {
                show.Visibility = Visibility.Collapsed;
                medium.Visibility = Visibility.Collapsed;
                high.Visibility = Visibility.Collapsed;
            }

            Grid.SetColumn(enabled, 0);
            Grid.SetColumn(show, 1);
            Grid.SetColumn(medium, 2);
            Grid.SetColumn(high, 3);
            Grid.SetColumn(unit, 4);

            grid.Children.Add(enabled);
            grid.Children.Add(show);
            grid.Children.Add(medium);
            grid.Children.Add(high);
            grid.Children.Add(unit);

            ReadoutRows.Children.Add(grid);

            enabled.Checked += (_, _) => OnChanged();
            enabled.Unchecked += (_, _) => OnChanged();
            show.SelectionChanged += (_, _) => OnChanged();
            medium.TextChanged += (_, _) => OnChanged();
            high.TextChanged += (_, _) => OnChanged();

            _rows.Add(new Row
            {
                Kind = kind,
                Enabled = enabled,
                Show = show,
                Medium = medium,
                High = high,
            });
        }
    }

    private static TextBox ThresholdBox() => new()
    {
        Width = 56,
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Center,
        TextAlignment = TextAlignment.Right,
    };

    // ------------------------------------------------------------------
    // Displays
    // ------------------------------------------------------------------

    private void OnViewLoaded(object sender, RoutedEventArgs e)
    {
        if (_watchingDisplays) return;

        SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
        _watchingDisplays = true;
    }

    private void OnViewUnloaded(object sender, RoutedEventArgs e)
    {
        if (!_watchingDisplays) return;

        SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        _watchingDisplays = false;
    }

    /// <summary>SystemEvents raises this off the UI thread; the list lives on it.</summary>
    private void OnDisplaysChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(new Action(LoadDisplays));

    /// <summary>
    /// Fills the picker, keeping the saved monitor selected even while it is
    /// unplugged, so that opening this page cannot change what it says.
    /// </summary>
    private void LoadDisplays()
    {
        var wasLoading = _loading;
        _loading = true;

        DisplayPicker.Items.Clear();
        object? selected = null;

        foreach (var choice in Screens.Choices(_settings.MenuBarDisplay))
        {
            DisplayPicker.Items.Add(choice);

            if (string.Equals(choice.Id, _settings.MenuBarDisplay, StringComparison.OrdinalIgnoreCase))
                selected = choice;
        }

        DisplayPicker.SelectedItem = selected ?? DisplayPicker.Items[0];

        _loading = wasLoading;
    }

    private void OnDisplayChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (DisplayPicker.SelectedItem is not DisplayChoice choice) return;
        if (string.Equals(choice.Id, _settings.MenuBarDisplay, StringComparison.Ordinal)) return;

        _settings.MenuBarDisplay = choice.Id;
        _settings.Save();
        _apply();
    }

    // ------------------------------------------------------------------
    // Reading and writing
    // ------------------------------------------------------------------

    private void Load()
    {
        _loading = true;

        LoadDisplays();

        foreach (var row in _rows)
        {
            var settings = _options.For(row.Kind);

            row.Enabled.IsChecked = settings.Enabled;
            row.Show.SelectedIndex = (int)settings.Show;
            row.Medium.Text = Number(settings.Medium);
            row.High.Text = Number(settings.High);
        }

        BarLogo.IsChecked = _options.ShowLogo;
        BarLabels.IsChecked = _options.ShowLabels;
        BarSplit.IsChecked = _options.SplitMetrics;
        Bar24Hour.IsChecked = _options.Use24Hour;

        TempUnit.SelectedIndex = (int)_options.Temperature;
        NetUnit.SelectedIndex = (int)_options.Network;
        MemoryBasisPicker.SelectedIndex = (int)_options.Memory;

        BarHeight.Value = _settings.MenuBarHeight;
        BarHeightValue.Text = Pixels(_settings.MenuBarHeight);

        BarSpacing.Value = _options.Spacing;
        BarSpacingValue.Text = Pixels(_options.Spacing);

        BarWidth.Value = _options.BarWidth;
        BarWidthValue.Text = Pixels(_options.BarWidth);

        NetScale.Value = _options.NetworkFullScale;
        NetScaleValue.Text = NetScaleText(_options.NetworkFullScale);

        DiskScale.Value = _options.DiskFullScale;
        DiskScaleValue.Text = DiskScaleText(_options.DiskFullScale);

        Rate1.IsChecked = _options.UpdateSeconds == 1;
        Rate2.IsChecked = _options.UpdateSeconds == 2;
        Rate5.IsChecked = _options.UpdateSeconds == 5;
        Rate10.IsChecked = _options.UpdateSeconds == 10;

        RateCost.Text = RateCostText(_options.UpdateSeconds);

        _loading = false;
    }

    private void OnChanged()
    {
        if (_loading) return;

        foreach (var row in _rows)
        {
            var settings = _options.For(row.Kind);

            settings.Enabled = row.Enabled.IsChecked == true;

            if (row.Show.SelectedIndex >= 0) settings.Show = (ShowAs)row.Show.SelectedIndex;

            // A box being edited is allowed to be unparsable for a keystroke or
            // two — the stored threshold simply does not move until it parses
            // again, rather than snapping to zero as the user deletes a digit.
            if (double.TryParse(row.Medium.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var medium))
                settings.Medium = medium;

            if (double.TryParse(row.High.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var high))
                settings.High = high;
        }

        _options.ShowLogo = BarLogo.IsChecked == true;
        _options.ShowLabels = BarLabels.IsChecked == true;
        _options.SplitMetrics = BarSplit.IsChecked == true;
        _options.Use24Hour = Bar24Hour.IsChecked == true;

        if (TempUnit.SelectedIndex >= 0) _options.Temperature = (TemperatureUnit)TempUnit.SelectedIndex;
        if (NetUnit.SelectedIndex >= 0) _options.Network = (NetworkUnit)NetUnit.SelectedIndex;
        if (MemoryBasisPicker.SelectedIndex >= 0) _options.Memory = (MemoryBasis)MemoryBasisPicker.SelectedIndex;

        _options.Spacing = BarSpacing.Value;
        _options.BarWidth = BarWidth.Value;
        _options.NetworkFullScale = NetScale.Value;
        _options.DiskFullScale = DiskScale.Value;

        _options.UpdateSeconds =
            Rate1.IsChecked == true ? 1 :
            Rate5.IsChecked == true ? 5 :
            Rate10.IsChecked == true ? 10 : 2;

        RateCost.Text = RateCostText(_options.UpdateSeconds);

        // The height is the window's business rather than the readouts', so it
        // stays in the shared settings alongside the rest of the geometry.
        if (Math.Abs(_settings.MenuBarHeight - BarHeight.Value) > 0.01)
        {
            _settings.MenuBarHeight = BarHeight.Value;
            _settings.Save();
        }

        // Sanitised before saving rather than after loading, so whatever is on
        // disk is always a file the bar can draw, however this page was driven.
        _options.Sanitise();
        _options.Save();
        _apply();
    }

    // ------------------------------------------------------------------
    // Small formatting
    // ------------------------------------------------------------------

    private static string Pixels(double value) =>
        ((int)Math.Round(value)).ToString(CultureInfo.CurrentCulture) + " px";

    private static string Number(double value) =>
        value.ToString(Math.Abs(value % 1) < 0.001 ? "0" : "0.##", CultureInfo.CurrentCulture);

    private static string DiskScaleText(double megabytesPerSecond) =>
        megabytesPerSecond >= 1000
            ? string.Create(CultureInfo.CurrentCulture, $"{megabytesPerSecond / 1000:0.0} GB/s")
            : string.Create(CultureInfo.CurrentCulture, $"{megabytesPerSecond:0} MB/s");

    private static string NetScaleText(double megabytesPerSecond)
    {
        var megabits = Readouts.ToMegabitsPerSecond(
            Readouts.MegabytesToBytesPerSecond(megabytesPerSecond));

        return string.Create(CultureInfo.CurrentCulture, $"{megabytesPerSecond:0.#} MB/s  ≈ {megabits:0} Mbps");
    }

    /// <summary>
    /// What the chosen rate costs, in the only terms that mean anything: this
    /// machine's own CPU. The figures are measured rather than guessed; the
    /// module's README says how.
    /// </summary>
    private static string RateCostText(int seconds) => seconds switch
    {
        1 => "Every second is the liveliest and the dearest. Measured on a twelve-core laptop with every " +
             "readout switched on, drives and USB included: about one per cent of one core, which is a " +
             "tenth of one per cent of the machine. " +
             Shared,
        2 => "Two seconds is the default: a readout nobody will notice lagging, for noticeably less work " +
             "than one second. " + Shared,
        5 => "Five seconds is comfortable for everything except watching a network transfer start. " + Shared,
        _ => "Ten seconds is as cheap as this gets: roughly a third off the one-second figure on the same " +
             "laptop, not a tenth of it. The clock still looks right; the rates will feel sluggish. " +
             Shared,
    };

    /// <summary>
    /// The caveat that belongs on all four, and the honest one: the tick is not
    /// where most of the cost is, so slowing it down saves less than it looks.
    /// </summary>
    private const string Shared =
        "Note that ten seconds is not ten times cheaper than one. The expensive sensors — the thermal " +
        "zone, the battery detail, the fans, the Bluetooth sweep, the USB enumeration — keep their own " +
        "slower schedules whatever is chosen here, or wait to be told the hardware changed. " +
        "The real saving is switching off readouts you do not look at. " +
        "Applies straight away.";
}
