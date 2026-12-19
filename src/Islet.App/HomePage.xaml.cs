// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.App;

/// <summary>
/// The dashboard: what the machine is doing, and what Islet is running.
///
/// Every reading here already existed somewhere in the suite — the island shows CPU,
/// the menu bar shows the network, the fan helper knows the temperatures — but each
/// was a glance, three words wide. This is the page where you can actually look at
/// the machine.
/// </summary>
public sealed partial class HomePage : UserControl
{
    private readonly Settings _settings;
    private readonly ModuleHost _host;
    private readonly DispatcherTimer _timer;
    private int _tick;

    public HomePage(Settings settings, ModuleHost host)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(host);
        _settings = settings;
        _host = host;

        InitializeComponent();
        BuildModuleTiles();

        EnableFansButton.Click += (_, _) => StartFans();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Refresh();

        // Polling only while the page is on screen. The app window spends most of
        // its life hidden in the tray, and a dashboard that keeps reading sensors
        // into a window nobody is looking at is exactly the kind of idle cost this
        // project exists to avoid.
        IsVisibleChanged += (_, e) =>
        {
            if ((bool)e.NewValue) { Refresh(); _timer.Start(); }
            else _timer.Stop();
        };

        Refresh();
    }

    private void Refresh()
    {
        _tick++;

        var system = SystemStats.Read();

        SetMeter(CpuValue, CpuBar, system.CpuPercent, $"{system.CpuPercent:0}%");
        CpuNote.Text = Environment.ProcessorCount + " logical processors";

        SetMeter(MemValue, MemBar, system.MemoryPercent, $"{system.MemoryPercent:0}%");
        MemNote.Text = $"{SystemStats.FormatBytes(system.MemoryUsedBytes)} of " +
                       $"{SystemStats.FormatBytes(system.MemoryTotalBytes)}";

        var disk = DiskAndNetwork.Disk();
        if (disk.TotalBytes > 0)
        {
            var usedPercent = (disk.TotalBytes - disk.FreeBytes) * 100.0 / disk.TotalBytes;
            SetMeter(DiskValue, DiskBar, usedPercent, $"{usedPercent:0}%");
            DiskNote.Text = $"{SystemStats.FormatBytes(disk.FreeBytes)} free on {disk.Drive}";
        }

        var net = DiskAndNetwork.Network();
        NetValue.Text = DiskAndNetwork.FormatRate(net.DownBytesPerSecond);
        NetNote.Text = "up " + DiskAndNetwork.FormatRate(net.UpBytesPerSecond);

        var battery = Power.Read();
        if (battery.HasBattery)
        {
            BatteryValue.Text = battery.PercentRemaining + "%";
            SetBar(BatteryBar, battery.PercentRemaining);
            // A resource reference rather than the brush itself: the palette is
            // exchanged when the theme changes, and a brush fetched once would stay
            // the colour it was when this row was last built.
            BatteryBar.SetResourceReference(Border.BackgroundProperty, battery.PercentRemaining switch
            {
                <= 15 => "Bad",
                <= 35 => "Warn",
                _ => "Good",
            });
            // A full laptop on mains reports neither charging nor a time remaining,
            // so asking only those two questions labelled a plugged-in machine
            // "On battery". The power source is the thing actually being asked.
            BatteryNote.Text = battery.IsCharging ? "Charging"
                : battery.Source == PowerSource.Mains ? "Plugged in"
                : battery.TimeRemaining is { } left ? $"About {left.Hours}h {left.Minutes}m left"
                : "On battery";
        }
        else
        {
            BatteryValue.Text = "Mains";
            BatteryNote.Text = "No battery on this machine";
        }

        UptimeValue.Text = $"Up {Describe(system.Uptime)}";

        // Temperatures move slowly and nvidia-smi costs a process launch, so they
        // run at a fifth of the rate of everything else.
        if (_tick % 5 == 1) RefreshTemperatures();
    }

    private void RefreshTemperatures()
    {
        var fans = Sensors.IsRunning ? Sensors.Read() : null;

        TempList.Children.Clear();
        foreach (var reading in Temperatures.ReadAll(fans).Where(r => r.HasValue).Take(5))
            TempList.Children.Add(TemperatureRow(reading));

        if (TempList.Children.Count == 0)
            TempList.Children.Add(new TextBlock
            {
                Text = "Nothing on this machine reports a temperature without administrator.",
                Style = (Style)FindResource("Hint"),
            });

        if (fans?.HasFans == true)
        {
            FanReadout.Text = fans.Fan2Rpm is > 0
                ? $"{fans.Fan1Rpm} / {fans.Fan2Rpm} rpm"
                : $"{fans.Fan1Rpm} rpm";
            EnableFansButton.Visibility = Visibility.Collapsed;
            FanHint.Text = "";
        }
        else
        {
            FanReadout.Text = "";
            EnableFansButton.Visibility = Sensors.IsRunning ? Visibility.Collapsed : Visibility.Visible;
            FanHint.Text = Sensors.IsRunning
                ? "The helper is running but this board reports no fans."
                : "Fan speeds come from the BIOS, which needs administrator. "
                  + "Islet stays unelevated; a separate read-only helper does the asking.";
        }
    }

    private static Grid TemperatureRow(TemperatureReading reading)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var name = new TextBlock
        {
            Text = reading.Name,
            FontSize = 12.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Ink");

        var hot = reading.CriticalCelsius is { } crit && reading.Celsius >= crit;
        var warm = reading.WarningCelsius is { } warn && reading.Celsius >= warn;

        var value = new TextBlock
        {
            Text = reading.Celsius!.Value.ToString("0", CultureInfo.CurrentCulture) + "\u00B0",
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
        };
        value.SetResourceReference(TextBlock.ForegroundProperty, hot ? "Bad" : warm ? "Warn" : "Ink");

        Grid.SetColumn(value, 1);
        row.Children.Add(name);
        row.Children.Add(value);
        return row;
    }

    private void StartFans()
    {
        // Sensors.Start() raises the UAC prompt. If the user says no, say so plainly
        // rather than leaving a button that looks like it did nothing.
        if (Sensors.Start())
        {
            _settings.ShowFans = true;
            _settings.Save();
            RefreshTemperatures();
        }
        else
        {
            FanHint.Text = Sensors.Declined
                ? "Left unelevated, so fan speeds stay unavailable."
                : Sensors.LastError ?? "The helper could not start.";
        }
    }

    private void BuildModuleTiles()
    {
        foreach (var module in _host.Modules)
            ModuleList.Items.Add(ModuleTile(module));
    }

    private Border ModuleTile(IModule module)
    {
        var card = new Border
        {
            Style = (Style)FindResource("Card"),
            Margin = new Thickness(0, 0, 12, 12),
            Padding = new Thickness(15, 13, 15, 13),
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        text.Children.Add(new TextBlock
        {
            Text = module.Name,
            Style = (Style)FindResource("SubHeading"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        text.Children.Add(new TextBlock
        {
            Text = module.IsAvailable
                ? module.Description
                : module.UnavailableReason ?? "Not available on this machine.",
            Style = (Style)FindResource("Hint"),

            // No MaxHeight here. It used to be 34 - two lines - and WPF does not
            // ellipsize wrapped text when it runs out of height, it just clips. So
            // every card on the first screen of the app ended mid-sentence with
            // nothing to say so: "showing the time and", "Windows caps this at",
            // "notification banners off, and". The descriptions run 76 to 116
            // characters and about sixty fit in two lines, so there was no window
            // width at which that looked deliberate rather than broken. Rows now
            // size to the tallest card, which costs height on a page that already
            // scrolls, and in exchange every sentence finishes.
        });

        var toggle = new CheckBox
        {
            Style = (Style)FindResource("Switch"),
            IsChecked = _host.IsRunning(module.Id),
            IsEnabled = module.IsAvailable,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 0, 0),
        };
        // The switch is a bare toggle with its label in a sibling TextBlock, so to a
        // screen reader all fifteen of these announced themselves as "checkbox, off"
        // and nothing more. Only visible by reading the accessibility tree, which is
        // where it was caught.
        System.Windows.Automation.AutomationProperties.SetName(toggle, module.Name);

        toggle.Checked += (_, _) => Set(module, on: true);
        toggle.Unchecked += (_, _) => Set(module, on: false);

        Grid.SetColumn(toggle, 1);
        grid.Children.Add(text);
        grid.Children.Add(toggle);
        card.Child = grid;
        return card;
    }

    private void Set(IModule module, bool on)
    {
        if (on) _host.Start(module); else _host.Stop(module);
        _settings.SetModuleEnabled(module.Id, on);
        _settings.Save();
    }

    private static void SetMeter(TextBlock value, FrameworkElement bar, double percent, string text)
    {
        value.Text = text;
        SetBar(bar, percent);
    }

    /// <summary>
    /// Width as a share of the track. The bar is inside its track Border, so the
    /// track's rendered width is the 100% mark — and it is zero until WPF has laid
    /// the page out, which is why this reads ActualWidth each time rather than
    /// caching it once.
    /// </summary>
    private static void SetBar(FrameworkElement bar, double percent)
    {
        if (bar.Parent is not FrameworkElement track) return;
        var full = track.ActualWidth;
        if (full <= 0) return;
        bar.Width = Math.Clamp(percent, 0, 100) / 100.0 * full;
    }

    private static string Describe(TimeSpan span) =>
        span.TotalDays >= 1 ? $"{(int)span.TotalDays}d {span.Hours}h"
        : span.TotalHours >= 1 ? $"{(int)span.TotalHours}h {span.Minutes}m"
        : $"{span.Minutes}m";
}
