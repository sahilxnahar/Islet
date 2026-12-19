// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Islet.Modules.Input;

/// <summary>
/// The module's page: which pointing devices Islet can see, what it will invert,
/// and the cleaning-mode timer.
///
/// Written in code rather than XAML for the same reason the display module's page
/// is: the device list is a length nobody knows until a mouse is plugged in.
///
/// The device list is on the page deliberately. Telling a wheel from a trackpad is
/// the one thing in this module that can be wrong, so the page shows what Islet
/// decided about every device rather than asking anybody to take it on trust.
/// </summary>
internal sealed class InputSettingsView : UserControl
{
    private readonly InputModule _module;
    private readonly InputOptions _options;
    private readonly StackPanel _devices;
    private readonly TextBlock _status;
    private readonly DispatcherTimer _refresh;

    internal InputSettingsView(InputModule module)
    {
        _module = module ?? throw new ArgumentNullException(nameof(module));
        _options = module.Options;

        _devices = new StackPanel();
        _status = Hint("");

        var root = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };
        root.Children.Add(ScrollCard());
        root.Children.Add(DeviceCard());
        root.Children.Add(CleaningCard());

        Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = root,
        };

        BuildDevices();

        // The counters change as you scroll, and a page that shows them frozen is
        // worse than one that does not show them at all. Stopped on unload, so a
        // page nobody is looking at costs nothing.
        _refresh = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };

        _refresh.Tick += (_, _) => UpdateStatus();
        Loaded += (_, _) => _refresh.Start();
        Unloaded += (_, _) => _refresh.Stop();
    }

    // ---- scroll ---------------------------------------------------------

    private Border ScrollCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "SCROLL DIRECTION", Style = Find("Heading") });

        panel.Children.Add(Hint(
            "Windows can only reverse the wheel per device, from the registry, as an " +
            "administrator, and only after the device has been re-enumerated. Islet does it " +
            "by watching which device each scroll came from, so the wheel and the trackpad " +
            "can differ."));

        panel.Children.Add(Switch("Reverse the wheel on a mouse", _options.InvertWheel,
            value => { _options.InvertWheel = value; Apply(); }));

        panel.Children.Add(Switch("Reverse the trackpad as well", _options.InvertTouchpad,
            value => { _options.InvertTouchpad = value; Apply(); }));

        panel.Children.Add(Switch("Reverse sideways scrolling too", _options.InvertHorizontal,
            value => { _options.InvertHorizontal = value; Apply(); }));

        panel.Children.Add(Switch("Reverse scrolling Islet cannot identify", _options.InvertUnknown,
            value => { _options.InvertUnknown = value; Apply(); }));

        panel.Children.Add(Hint(
            "The last one covers Remote Desktop and virtual machines, where no device " +
            "is reported at all. Off, so anything Islet is unsure about is left exactly " +
            "as Windows sent it."));

        panel.Children.Add(_status);
        UpdateStatus();

        return new Border { Style = Find("Card"), Child = panel };
    }

    private void UpdateStatus()
    {
        var inverter = _module.Inverter;
        _status.Text = inverter is null ? "Switch the module on to see what it is doing." : inverter.Summary();
    }

    // ---- devices --------------------------------------------------------

    private Border DeviceCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "POINTING DEVICES", Style = Find("Heading") });
        panel.Children.Add(_devices);

        var again = new Button
        {
            Content = "Look again",
            Style = Find("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 10, 0, 0),
        };

        again.Click += (_, _) =>
        {
            _module.Watcher?.RefreshDevices();
            BuildDevices();
        };

        panel.Children.Add(again);
        return new Border { Style = Find("Card"), Child = panel };
    }

    private void BuildDevices()
    {
        _devices.Children.Clear();

        var watcher = _module.Watcher;
        var devices = watcher?.Devices ?? [];

        if (watcher is null)
        {
            _devices.Children.Add(Hint("Switch the module on and Islet will list what it can see."));
            return;
        }

        if (!watcher.IsRunning)
        {
            _devices.Children.Add(Hint(
                $"Raw input is not available ({watcher.Failure ?? "reason not recorded"}), so devices " +
                "cannot be told apart. Scrolling is classified by the shape of the deltas instead, " +
                "which is a guess."));
        }

        if (devices.Count == 0)
        {
            _devices.Children.Add(Hint("No mouse or trackpad reported."));
            return;
        }

        foreach (var device in devices)
        {
            var row = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };

            row.Children.Add(new TextBlock
            {
                Text = device.Kind switch
                {
                    PointerKind.Touchpad => "Trackpad",
                    PointerKind.Wheel => "Mouse",
                    _ => "Unknown",
                },
            });

            row.Children.Add(Hint(device.Detail));
            row.Children.Add(Hint(Shorten(device.Name)));
            _devices.Children.Add(row);
        }
    }

    /// <summary>
    /// A device path is a hundred characters of which eight matter. Keep the part
    /// that names the hardware and drop the interface GUID.
    /// </summary>
    private static string Shorten(string path)
    {
        if (string.IsNullOrEmpty(path)) return "(no device path)";

        var brace = path.IndexOf('{', StringComparison.Ordinal);
        return brace > 1 ? path[..(brace - 1)] : path;
    }

    // ---- cleaning -------------------------------------------------------

    private Border CleaningCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "CLEANING MODE", Style = Find("Heading") });

        panel.Children.Add(Hint(
            "Switches the keyboard, mouse and trackpad off for a moment so you can wipe the " +
            "screen without typing into whatever is in front of you."));

        panel.Children.Add(Slider("Lock for", _options.CleaningSeconds,
            Countdown.MinimumSeconds, Countdown.MaximumSeconds,
            value => { _options.CleaningSeconds = Countdown.Clamp((int)value); Apply(); }));

        var start = new Button
        {
            Content = "Start cleaning mode",
            Style = Find("PrimaryButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 12, 0, 0),
        };

        start.Click += (_, _) => _module.StartCleaning();
        panel.Children.Add(start);

        panel.Children.Add(Hint(
            $"{EscapeSequence.Instruction}. It also unlocks on its own when the timer runs out, " +
            "and a watchdog that does not depend on the rest of Islet unlocks it a second later " +
            "if anything has gone wrong."));

        return new Border { Style = Find("Card"), Child = panel };
    }

    // ---- small builders -------------------------------------------------

    private void Apply() => _module.ApplyOptions(_options);

    private static CheckBox Switch(string label, bool value, Action<bool> apply)
    {
        var box = new CheckBox
        {
            Content = label,
            IsChecked = value,
            Margin = new Thickness(0, 8, 0, 0),
        };

        box.Checked += (_, _) => apply(true);
        box.Unchecked += (_, _) => apply(false);
        return box;
    }

    private static Grid Slider(string label, double value, double min, double max, Action<double> apply)
    {
        var grid = new Grid { Margin = new Thickness(0, 12, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });

        var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(name, 0);

        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            VerticalAlignment = VerticalAlignment.Center,
            IsSnapToTickEnabled = true,
            TickFrequency = 5,
            IsMoveToPointEnabled = true,
            SmallChange = 5,
            LargeChange = 30,
        };

        Grid.SetColumn(slider, 1);

        var readout = new TextBlock
        {
            Text = Seconds(slider.Value),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Style = Find("Hint"),
        };

        Grid.SetColumn(readout, 2);

        slider.ValueChanged += (_, e) =>
        {
            readout.Text = Seconds(e.NewValue);
            apply(e.NewValue);
        };

        grid.Children.Add(name);
        grid.Children.Add(slider);
        grid.Children.Add(readout);
        return grid;
    }

    private static string Seconds(double value) =>
        ((int)value).ToString(CultureInfo.CurrentCulture) + " s";

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        Style = Find("Hint"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 4, 0, 0),
    };

    private static Style? Find(string key) => Application.Current?.TryFindResource(key) as Style;
}
