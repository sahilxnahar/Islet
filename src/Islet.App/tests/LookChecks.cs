// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using Islet.Shared;
using static Islet.App.Tests.Program;

namespace Islet.App.Tests;

internal static class LookChecks
{
    internal static void Run()
    {
        // About twenty of the modules' own check programs read the file this way, without Islet.
        var text = File.ReadAllText(Path.Combine(Stage.Source, "Theme.xaml"));
        Check(!text.Contains("clr-namespace:Islet", StringComparison.Ordinal), "Theme.xaml needs nothing from Islet.App, so a module can load it as text");
        Check(XamlReader.Parse(text) is ResourceDictionary, "Theme.xaml can be read as text");

        Motion.SlideSwitches();
        var alone = new CheckBox { Content = "Stands alone" };
        var under = new TextBlock { Text = "Why", Margin = new Thickness(26, 2, 0, 0) };
        var beside = new CheckBox { Content = "Beside a button" };
        var chosen = new CheckBox { Content = "One of a list" };
        var list = new StackPanel { Children = { chosen } };
        list.SetValue(SettingRows.IsListProperty, true);
        var page = new StackPanel
        {
            Width = 500,
            Children = { alone, under, new StackPanel { Orientation = Orientation.Horizontal, Children = { beside } }, list },
        };
        SettingRows.Use(page);

        var slider = new SpokenSlider { Value = 4 };
        page.Children.Add(slider);
        SettingRows.StyleSliders(page);

        var more = Look.More("this switch", "First.", "Second.");
        page.Children.Add(more);
        var window = Stage.Show(new Window { Content = page, Width = 600, Height = 400 });

        Check(Knob(alone) is not null, "a tick box in a row of its own is a switch");
        Check(Knob(beside) is null && Knob(chosen) is null, "one beside a button, or in a list to choose from, is still a tick box");
        Check(under.Margin.Left == 0, "the explanation under a switch starts where the switch's words do");
        Check(alone.ActualWidth == 500, "the whole row can be pressed");

        var peer = UIElementAutomationPeer.CreatePeerForElement(alone);
        Check(peer.GetName() == "Stands alone" && peer.GetPattern(PatternInterface.Toggle) is IToggleProvider, "a screen reader still finds a check box, with its words");
        ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)!).Toggle();
        Stage.Settle();
        Check(alone.IsChecked == true && Knob(alone)!.HorizontalAlignment == HorizontalAlignment.Right, "and can press it");

        Check(slider.Template.FindName("PART_Track", slider) is Track { Thumb.ActualWidth: 16 }, "a slider made from Slider looks like the others");

        Motion.Pretend = false;
        Knob(alone)!.RenderTransform = Transform.Identity;
        alone.IsChecked = false;
        Check(Knob(alone)!.RenderTransform is not TranslateTransform, "with animation effects off, the switch does not slide");
        Motion.Pretend = true;
        alone.IsChecked = true;
        Check(Knob(alone)!.RenderTransform is TranslateTransform { HasAnimatedProperties: true }, "with them on, it does");
        Stage.Wait(300);
        Check(Knob(alone)!.RenderTransform is TranslateTransform { X: 0 }, "and ends where it should");
        Motion.Pretend = null;

        var fold = Stage.Under<ToggleButton>(more).Single();
        var hidden = more.Children[1];
        Check(!hidden.IsVisible && AutomationProperties.GetName(fold).Contains("this switch", StringComparison.Ordinal), "a fold starts closed, and says what it is about");
        fold.IsChecked = true;
        Stage.Settle();
        Check(hidden.IsVisible, "and opens");
        window.Close();
    }

    /// <summary>As the modules' own are: a class of its own, so that it can say more.</summary>
    private sealed class SpokenSlider : Slider;

    private static FrameworkElement? Knob(CheckBox box) => box.Template.FindName("Knob", box) as FrameworkElement;
}
