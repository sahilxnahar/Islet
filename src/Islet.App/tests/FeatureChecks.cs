// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Islet.Core;
using static Islet.App.Tests.Program;

namespace Islet.App.Tests;

internal static class FeatureChecks
{
    internal static void Run()
    {
        var settings = new Settings();
        var host = new ModuleHost();
        var opened = new List<string>();

        // Forty, some nobody has heard of, which is how a new one looks the day it arrives.
        var island = new Pretend("dynamic-island", "Dynamic Island");
        var broken = new Pretend("mixer", "Volume mixer") { Fails = true };
        host.Register(island);
        host.Register(broken);
        host.Register(new Pretend("camera", "Camera", available: false));
        for (var i = 0; i < 37; i++) host.Register(new Pretend($"new-{i}", $"New thing {i}"));
        host.Start(island);

        var page = new FeaturesPage(settings, host, opened.Add);
        var window = Stage.Show(new Window { Content = page, Width = 900, Height = 700 });
        Stage.Wait(200);

        var switches = Switches(page);
        Check(switches.Count == 40, $"there is a card for each of the 40 modules, with nothing written for the new ones ({switches.Count})");
        Check(switches.All(s => AutomationProperties.GetName(s).Length > 0) && Cards(page).All(c => AutomationProperties.GetName(c).Length > 0), "every card and switch has a name of its own");
        Check(Of("Dynamic Island").IsChecked == true && Of("New thing 3").IsChecked == false, "the switches show what is running");
        Check(!Of("Camera").IsEnabled && Says("Needs something this one has not got."), "one that cannot run here says why, and cannot be pressed");

        Of("New thing 3").IsChecked = true;
        Check(host.IsRunning("new-3") && settings.Modules["new-3"], "the switch turns it on, and it is remembered");
        Of("New thing 3").IsChecked = false;
        Check(!host.IsRunning("new-3") && !settings.Modules["new-3"], "and off");

        Of("Volume mixer").IsChecked = true;
        Stage.Settle();
        Check(Says("Did not start"), "one that does not start says so");

        host.Stop(island);
        Stage.Settle();
        Check(Of("Dynamic Island").IsChecked == false, "one that is switched off somewhere else is followed");

        Cards(page).First(c => AutomationProperties.GetName(c).StartsWith("Dynamic Island", StringComparison.Ordinal)).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check(opened.SequenceEqual(["dynamic-island"]), "pressing the card opens its page");

        // ---- finding one
        page.Search("notch");
        Stage.Settle();
        Check(Shown() == 1, "an everyday word finds it");
        page.Search("nothing is called this");
        Stage.Settle();
        Check(Shown() == 0 && Says("No feature matches that."), "a word for nothing says so");
        page.Search("");
        Choose("On screen");
        Check(Shown() == 1, "a group shows only what is in it");
        Choose("All");

        // ---- a setup
        Choose("Essentials");
        Check(Says("Will switch on: Dynamic Island, Volume mixer.") || Says("Will switch on: Dynamic Island."), "a setup says what it will switch on");
        Check(!host.IsRunning("dynamic-island"), "and does nothing yet");
        Button("Switch").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Stage.Wait(200);
        Check(host.IsRunning("dynamic-island") && Of("Dynamic Island").IsChecked == true, "the button does it, and the cards follow");
        Button("Undo").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Stage.Wait(100);
        Check(!host.IsRunning("dynamic-island") && Of("Dynamic Island").IsChecked == false, "and Undo puts it back");

        // ---- sizes
        foreach (var (width, columns) in ((double, int)[])[(560, 1), (900, 3), (1400, 4)])
        {
            window.Width = width;
            Stage.Settle();
            var grid = Stage.Under<CardGrid>(page).Single();
            var right = Cards(page).Max(c => c.TranslatePoint(new Point(c.ActualWidth, 0), page).X);
            Check(right <= page.ActualWidth && grid.Columns >= columns, $"at {width} wide there are {grid.Columns} columns and none is cut off");
        }

        window.Close();
        host.Start(island);
        Check(true, "a module that starts after the page has gone does no harm");

        CheckBox Of(string name) => Switches(page).First(s => AutomationProperties.GetName(s) == $"Turn {name} on or off");
        bool Says(string words) => Stage.Under<TextBlock>(page).Any(t => t.IsVisible && t.Text == words);
        int Shown() => Cards(page).Count(c => c.IsVisible);
        Button Button(string starts) => Stage.Under<Button>(page).First(b => b.IsVisible && b.Content is string s && s.StartsWith(starts, StringComparison.Ordinal));
        void Choose(string name)
        {
            Stage.Under<RadioButton>(page).First(r => (string)r.Content == name).IsChecked = true;
            Stage.Settle();
        }
    }

    private static List<CheckBox> Switches(DependencyObject page) => [.. Stage.Under<CheckBox>(page)];

    private static List<Button> Cards(DependencyObject page) => [.. Stage.Under<CardGrid>(page).SelectMany(Stage.Under<Button>)];
}
