// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.Display;

/// <summary>
/// One card per attached screen, each with whatever that screen can actually do.
///
/// Written in code rather than XAML because the page is a list of a length nobody
/// knows until a monitor is plugged in, and a DataTemplate over three different
/// shapes of card is harder to follow than the loop that builds them.
/// </summary>
internal sealed class DisplaySettingsView : UserControl
{
    private readonly DisplayModule _module;
    private bool _watchingScreens;
    private readonly StackPanel _cards;

    public DisplaySettingsView(DisplayModule module)
    {
        _module = module ?? throw new ArgumentNullException(nameof(module));

        _cards = new StackPanel();

        var root = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };
        root.Children.Add(Intro());
        root.Children.Add(_cards);
        root.Children.Add(RestoreCard());

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = root,
        };

        Build();

        // A monitor can arrive or leave while this page is open, and a page showing
        // a screen that is no longer there would be worse than useless. Subscribing
        // on Loaded rather than in the constructor matters: pages are kept and
        // reshown, and a constructor-time subscription is torn off by the first
        // Unloaded and never restored, so the page silently stops noticing.
        Loaded += OnViewLoaded;
        Unloaded += OnViewUnloaded;
    }

    private void OnViewLoaded(object sender, RoutedEventArgs e)
    {
        if (_watchingScreens) return;

        SystemEvents.DisplaySettingsChanged += OnScreensChanged;
        _watchingScreens = true;
    }

    private void OnViewUnloaded(object sender, RoutedEventArgs e)
    {
        if (!_watchingScreens) return;

        SystemEvents.DisplaySettingsChanged -= OnScreensChanged;
        _watchingScreens = false;
    }

    private void OnScreensChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(Build);

    private static StackPanel Intro()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        panel.Children.Add(Hint(
            "Windows moves the built-in panel and nothing else. Islet talks to an " +
            "external monitor over DDC/CI — the same channel its own buttons use — " +
            "so the picture stays correct instead of being faded."));
        return panel;
    }

    private void Build()
    {
        _cards.Children.Clear();

        var screens = Screens.All();
        if (screens.Count == 0)
        {
            _cards.Children.Add(Hint("No screens reported. That should not happen."));
            return;
        }

        foreach (var screen in screens) _cards.Children.Add(CardFor(screen));
    }

    private Border CardFor(ScreenInfo screen)
    {
        var target = Brightness.Describe(screen);
        var setting = _module.Options.For(screen.Id);

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = screen.Label.ToUpperInvariant(),
            Style = Find("Heading"),
        });

        if (target.IsAdjustable)
        {
            var now = Brightness.Read(screen) ?? setting.Brightness ?? 50;
            panel.Children.Add(Hint(target.Kind == BrightnessKind.Internal
                ? "The built-in panel, over WMI."
                : $"Over DDC/CI. This monitor reports a range of {target.Minimum} to {target.Maximum}."));
            panel.Children.Add(Slider("Brightness", $"{screen.Label} brightness, percent",
                now, 0, 100, value =>
            {
                if (!_module.SetBrightness(screen, (int)value))
                {
                    Log.Write($"display: {screen.Label} refused a brightness change");
                }
            }));
        }
        else
        {
            panel.Children.Add(Hint(
                "This screen did not answer on DDC/CI. Many monitors ship with it " +
                "switched off — look for DDC/CI or a similar entry in the monitor's " +
                "own menu. Until then, only the software sheet below will work."));
        }

        panel.Children.Add(Slider("Dim further", $"{screen.Label} extra dimming, percent",
            setting.Dim * 100, 0,
            DimOverlay.MaximumDim * 100,
            value => _module.SetDim(screen, value / 100.0)));

        panel.Children.Add(Hint(
            "Dimming lays a black sheet over the screen. It does not touch the " +
            "backlight, so it saves no power — but it goes below what the hardware " +
            "will do, and it works on a monitor that refuses DDC/CI."));

        return new Border { Style = Find("Card"), Child = panel };
    }

    private Border RestoreCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "WHEN ISLET STARTS", Style = Find("Heading") });

        var box = new CheckBox
        {
            Content = "Put each screen back where I left it",
            IsChecked = _module.Options.RestoreOnStart,
            Margin = new Thickness(0, 4, 0, 4),
        };
        box.Checked += (_, _) => { _module.Options.RestoreOnStart = true; _module.Options.Save(); };
        box.Unchecked += (_, _) => { _module.Options.RestoreOnStart = false; _module.Options.Save(); };

        panel.Children.Add(box);
        panel.Children.Add(Hint(
            "Off unless you ask for it. Screens changing brightness by themselves at " +
            "sign-in is alarming when you have forgotten why."));

        return new Border { Style = Find("Card"), Child = panel };
    }

    // ---- small builders ----

    /// <summary>
    /// A labelled slider. <paramref name="spoken"/> is what a screen reader says: it
    /// names the screen as well as the unit, because this page repeats the same two
    /// sliders once per monitor and "Brightness" alone would be the same word twice.
    /// </summary>
    private static Grid Slider(string label, string spoken, double value, double min, double max,
        Action<double> apply)
    {
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });

        var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(name, 0);

        var slider = new Islet.A11y.SpokenValueSlider
        {
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            VerticalAlignment = VerticalAlignment.Center,
            IsSnapToTickEnabled = true,
            TickFrequency = 1,

            // Click anywhere on the track and the thumb goes there. WPF defaults
            // this off, which on a brightness slider means clicking the track
            // nudges by a single per cent and feels broken.
            IsMoveToPointEnabled = true,
            SmallChange = 1,
            LargeChange = 10,
        };
        AutomationProperties.SetName(slider, spoken);
        Grid.SetColumn(slider, 1);

        var readout = new TextBlock
        {
            Text = ((int)slider.Value).ToString(CultureInfo.CurrentCulture) + "%",
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Style = Find("Hint"),
        };
        Grid.SetColumn(readout, 2);

        slider.ValueChanged += (_, e) =>
        {
            readout.Text = ((int)e.NewValue).ToString(CultureInfo.CurrentCulture) + "%";
            apply(e.NewValue);
        };

        grid.Children.Add(name);
        grid.Children.Add(slider);
        grid.Children.Add(readout);
        return grid;
    }

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        Style = Find("Hint"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 4, 0, 0),
    };

    private static System.Windows.Style? Find(string key) =>
        Application.Current?.TryFindResource(key) as System.Windows.Style;
}
