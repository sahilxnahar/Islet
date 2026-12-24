// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.A11y;

namespace Islet.Modules.Power;

/// <summary>
/// The module's page: a card for each part, its switch first. Saved the moment anything
/// changes, like every other page in the suite.
/// </summary>
internal sealed class PowerSettingsView : UserControl
{
    private readonly PowerModule _module;
    private readonly PowerOptions _options;

    private readonly TextBlock _batteryNow = Hint("");
    private readonly Button _byHand = new()
    {
        HorizontalAlignment = HorizontalAlignment.Left,
        Margin = new Thickness(0, 12, 0, 0),
    };

    private readonly TextBlock _themeNow = Hint("");
    private readonly TextBlock _lightSwitch = Hint("");

    internal PowerSettingsView(PowerModule module)
    {
        _module = module;
        _options = module.Options;

        var root = new StackPanel();
        root.Children.Add(BatteryCard());
        root.Children.Add(ThemeCard());
        Content = root;

        // Listening only while somebody can see it, or every visit to the page would leave
        // another listener behind.
        Loaded += (_, _) => Follow(Window.GetWindow(this));
        Unloaded += (_, _) => Follow(null);
        ShowNow();
    }

    private Window? _window;

    /// <summary>
    /// The window as well as the module, because PowerToys' switch is in another program:
    /// coming back from there is the moment to look again.
    /// </summary>
    private void Follow(Window? window)
    {
        if (_window is not null)
        {
            _window.Activated -= OnActivated;
            _module.Changed -= ShowNow;
        }

        _window = window;
        if (_window is null) return;

        _window.Activated += OnActivated;
        _module.Changed += ShowNow;
        ShowNow();
    }

    private void OnActivated(object? sender, EventArgs e) => ShowNow();

    // ---- battery mode ----

    private Border BatteryCard()
    {
        var panel = Card("BATTERY MODE");

        if (!_module.HasBattery)
        {
            panel.Children.Add(Hint(
                "Not available here: this computer has no battery, so it is never unplugged " +
                "and still running. The part below works on any computer."));
            return new Border { Style = Find("Card"), Child = panel };
        }

        var choices = new StackPanel { IsEnabled = _options.BatteryMode };

        panel.Children.Add(Switch("Save power when the laptop is unplugged", _options.BatteryMode, on =>
        {
            choices.IsEnabled = on;
            _module.EditBattery(o => o.BatteryMode = on);
        }));

        panel.Children.Add(Hint(
            "It starts three seconds after the cable comes out, and everything goes back " +
            "three seconds after it goes in. Anything you change by hand in between stays the " +
            "way you left it."));

        AddBrightness(choices);
        AddPlan(choices);
        AddModules(choices);
        panel.Children.Add(choices);

        panel.Children.Add(_batteryNow);

        _byHand.Click += (_, _) => _module.TurnBatteryMode(!_module.IsBatteryModeOn);
        panel.Children.Add(_byHand);

        return new Border { Style = Find("Card"), Child = panel };
    }

    private void AddBrightness(StackPanel panel)
    {
        var value = new TextBlock
        {
            Text = Percent(_options.Brightness),
            Width = 44,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var slider = new SpokenValueSlider
        {
            Minimum = PowerOptions.MinBrightness,
            Maximum = 100,
            Value = _options.Brightness,
            SmallChange = 5,
            LargeChange = 10,
            TickFrequency = 5,
            IsSnapToTickEnabled = true,
            IsMoveToPointEnabled = true,
            IsEnabled = _options.LowerBrightness,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(slider, "Brightness on battery, percent");

        slider.ValueChanged += (_, _) =>
        {
            var percent = (int)Math.Round(slider.Value);
            value.Text = Percent(percent);
            _module.EditBattery(o => o.Brightness = percent, soon: true);
        };

        panel.Children.Add(Tick("Lower the built-in screen's brightness", _options.LowerBrightness, on =>
        {
            slider.IsEnabled = on;
            _module.EditBattery(o => o.LowerBrightness = on);
        }));

        var row = new DockPanel { Margin = new Thickness(26, 8, 0, 0) };
        DockPanel.SetDock(value, Dock.Right);
        row.Children.Add(value);
        row.Children.Add(slider);
        panel.Children.Add(row);

        panel.Children.Add(Inset("If the screen is already darker than this, it is left alone."));
    }

    private void AddPlan(StackPanel panel)
    {
        var plans = _module.Plans.All().ToList();
        if (_options.Plan is { } chosen && plans.TrueForAll(p => p.Id != chosen))
            plans.Add(new PowerPlan(chosen, _module.Plans.Exists(chosen) ? _module.Plans.NameOf(chosen) : "A plan this computer no longer has"));

        // Nothing to choose between, which is how most laptops now leave the factory.
        if (plans.Count < 2)
        {
            panel.Children.Add(new TextBlock { Text = "Power plan", Margin = new Thickness(0, 14, 0, 0) });
            panel.Children.Add(Hint(
                "This computer has one power plan, so there is no other to switch to. Windows " +
                "keeps a separate power mode for battery: Settings, System, Power & battery."));
            return;
        }

        var idle = Inset("");
        var shown = _options.Plan ?? (plans.Exists(p => p.Id == PowerPlan.Saver) ? PowerPlan.Saver : plans[0].Id);
        ShowIdle(shown);

        var box = Choice("Power plan to use on battery", [.. plans.Select(p => p.Id)], shown,
            id => plans.First(p => p.Id == id).Name,
            id =>
            {
                ShowIdle(id);
                _module.EditBattery(o => o.Plan = id);
            });
        box.IsEnabled = _options.ChangePlan;
        box.Margin = new Thickness(26, 8, 0, 0);

        panel.Children.Add(Tick("Switch to another power plan", _options.ChangePlan, on =>
        {
            box.IsEnabled = on;
            _module.EditBattery(o =>
            {
                o.ChangePlan = on;
                if (on && box.SelectedItem is ComboBoxItem { Tag: Guid id }) o.Plan = id;
            });
        }));
        panel.Children.Add(box);
        panel.Children.Add(idle);
        panel.Children.Add(Inset("While game mode is on, the game keeps its plan and this one waits until game mode ends."));

        // A plan is more than speed. Somebody whose laptop never sleeps on battery would
        // otherwise find out that this one does by coming back to a sleeping laptop.
        void ShowIdle(Guid plan) => Say(idle, _module.Plans.IdleOnBattery(plan) is ({ } screen, { } sleep)
            ? $"This plan has its own idle times. On battery, the screen {When("turns off", screen)} and the laptop {When("goes to sleep", sleep)}."
            : null);
    }

    private static string When(string what, int seconds) => seconds switch
    {
        0 => $"never {what}",
        < 60 => $"{what} after {seconds} seconds",
        < 120 => $"{what} after 1 minute",
        _ => string.Create(CultureInfo.CurrentCulture, $"{what} after {seconds / 60} minutes"),
    };

    private void AddModules(StackPanel panel)
    {
        if (_module.Modules?.Candidates() is not { } modules) return;

        var offered = modules.Where(m => m.IsEnabled || _options.PauseModules.Contains(m.Id)).ToList();
        if (offered.Count == 0) return;

        panel.Children.Add(new TextBlock { Text = "Parts of Islet to stop on battery", Margin = new Thickness(0, 14, 0, 0) });

        foreach (var module in offered)
        {
            var box = Tick(module.Name, _options.PauseModules.Contains(module.Id), on => _module.EditBattery(o =>
            {
                o.PauseModules.Remove(module.Id);
                if (on) o.PauseModules.Add(module.Id);
            }));
            AutomationProperties.SetName(box, $"Stop on battery: {module.Name}");
            box.Margin = new Thickness(26, 8, 0, 0);
            panel.Children.Add(box);
        }

        panel.Children.Add(Inset(
            "They start again when the laptop is plugged in. One that is in the middle of " +
            "something, such as a focus block, is stopped all the same."));
    }

    // ---- dark theme by time ----

    private Border ThemeCard()
    {
        var panel = Card("DARK THEME BY TIME");
        var times = new StackPanel { IsEnabled = _options.ThemeByTime };

        panel.Children.Add(Switch("Switch Windows between light and dark at set times", _options.ThemeByTime, on =>
        {
            times.IsEnabled = on;
            _module.EditTheme(o => o.ThemeByTime = on);
        }));

        times.Children.Add(TimeRow("Light from", "Time to switch to light", _options.LightAt, value => _module.EditTheme(o => o.LightAt = value)));
        times.Children.Add(TimeRow("Dark from", "Time to switch to dark", _options.DarkAt, value => _module.EditTheme(o => o.DarkAt = value)));
        panel.Children.Add(times);

        panel.Children.Add(_lightSwitch);
        panel.Children.Add(_themeNow);
        panel.Children.Add(Hint(
            "If you switch the theme yourself, it stays that way until the next of these times. " +
            "A time that passes while the laptop is asleep is caught up with when it wakes."));

        return new Border { Style = Find("Card"), Child = panel };
    }

    private static DockPanel TimeRow(string label, string spoken, TimeOnly selected, Action<TimeOnly> apply)
    {
        var times = Enumerable.Range(0, 96).Select(quarter => new TimeOnly(quarter / 4, quarter % 4 * 15)).ToList();

        // A time from a hand-edited file joins the list instead of being rounded to one that
        // is on it, so that looking at the page cannot change the file.
        if (!times.Contains(selected)) times.Add(selected);
        times.Sort();

        var box = Choice(spoken, times, selected, Clock, apply);
        box.Width = 130;
        box.HorizontalAlignment = HorizontalAlignment.Left;

        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        row.Children.Add(new TextBlock { Text = label, Width = 90, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(box);
        return row;
    }

    // ---- what is true at the moment ----

    private void ShowNow()
    {
        const string ModuleOff = "Nothing here happens until this page's main switch, at the top, is on.";

        _byHand.IsEnabled = _module.CanTurnBatteryMode;
        _byHand.Content = _module.IsBatteryModeOn ? "Turn battery mode off now" : "Turn battery mode on now";
        _byHand.Visibility = _options.BatteryMode ? Visibility.Visible : Visibility.Collapsed;

        Say(_batteryNow, !_options.BatteryMode ? null
            : !_module.IsRunning ? ModuleOff
            : !_options.AnythingTicked ? "Nothing is ticked, so there is nothing for it to do."
            : !_module.IsBatteryModeOn ? "Battery mode is off at the moment."
            : _module.BatteryActions is { Count: > 0 } done ? $"Battery mode is on: {string.Join("; ", done)}."
            : "Battery mode is on. Nothing needed changing.");

        var other = _module.Theme.LightSwitchIsRunning;
        Say(_lightSwitch, !other ? null
            : "PowerToys Light Switch is running and does this same job. Only one of the two should " +
              "be on. While Light Switch runs, Islet leaves the theme to it" +
              (_options.ThemeByTime
                  ? ". To use these times instead, switch Light Switch off in PowerToys."
                  : ", so there is no need to switch this on as well."));

        Say(_themeNow, !_options.ThemeByTime ? null
            : !_module.IsRunning ? ModuleOff
            : _module.NextThemeChange is not { } next ? "The two times are the same, so nothing will change. Pick two different ones."
            : other ? null
            : $"Next change: {(next.Dark ? "dark" : "light")} at {Clock(TimeOnly.FromDateTime(next.AtUtc.ToLocalTime()))}.");
    }

    private static void Say(TextBlock where, string? what)
    {
        where.Text = what ?? "";
        where.Visibility = what is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string Percent(int value) => value.ToString(CultureInfo.CurrentCulture) + "%";

    private static string Clock(TimeOnly time) => time.ToString("t", CultureInfo.CurrentCulture);

    // ---- pieces every page has ----

    private static ComboBox Choice<T>(string spoken, IReadOnlyList<T> choices, T selected, Func<T, string> describe, Action<T> apply)
    {
        var box = new ComboBox { VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, spoken);

        foreach (var choice in choices)
        {
            var item = new ComboBoxItem { Content = describe(choice), Tag = choice };
            box.Items.Add(item);
            if (EqualityComparer<T>.Default.Equals(choice, selected)) box.SelectedItem = item;
        }

        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is ComboBoxItem { Tag: T value }) apply(value);
        };

        return box;
    }

    private static StackPanel Card(string heading)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = heading, Style = Find("Heading") });
        return panel;
    }

    private static CheckBox Switch(string label, bool value, Action<bool> apply)
    {
        // Checked and Unchecked, never Click, which a screen reader does not raise.
        var box = new CheckBox { Content = label, IsChecked = value };
        box.Checked += (_, _) => apply(true);
        box.Unchecked += (_, _) => apply(false);
        return box;
    }

    private static CheckBox Tick(string label, bool value, Action<bool> apply)
    {
        var box = Switch(label, value, apply);
        box.Margin = new Thickness(0, 14, 0, 0);
        return box;
    }

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        Style = Find("Hint"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 8, 0, 0),
    };

    private static TextBlock Inset(string text)
    {
        var hint = Hint(text);
        hint.Margin = new Thickness(26, 6, 0, 0);
        return hint;
    }

    private static Style? Find(string key) => Application.Current?.TryFindResource(key) as Style;
}
