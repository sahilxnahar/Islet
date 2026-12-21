// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Islet.Modules.Wallpaper;

/// <summary>The folder, how often, and whether screens differ.</summary>
internal sealed class WallpaperSettingsView : UserControl
{
    internal WallpaperSettingsView(WallpaperOptions options, WallpaperModule module)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };

        // Declared first because the handlers below close over it.
        var count = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0),
            Opacity = 0.75,
        };
        count.SetResourceReference(TextBlock.ForegroundProperty, "Muted");

        var folder = new TextBox
        {
            Text = options.Folder,
            Margin = new Thickness(0, 8, 0, 0),
        };
        AutomationProperties.SetName(folder, "Folder of pictures to rotate through");
        AutomationProperties.SetHelpText(folder,
            "A full path. Pictures directly in this folder only, not in folders inside it.");
        folder.LostFocus += (_, _) =>
        {
            options.Folder = folder.Text.Trim();
            options.Save();
            module.StartOrStopTimer();
            ShowCount();
        };
        panel.Children.Add(Labelled("Pictures folder", folder));

        var minutes = new TextBox
        {
            Text = options.EveryMinutes.ToString(CultureInfo.CurrentCulture),
            Margin = new Thickness(0, 8, 0, 0),
        };
        AutomationProperties.SetName(minutes, "Minutes between wallpaper changes");
        AutomationProperties.SetHelpText(minutes, "Zero means never change on its own.");
        minutes.LostFocus += (_, _) =>
        {
            options.EveryMinutes = int.TryParse(minutes.Text, NumberStyles.Integer,
                CultureInfo.CurrentCulture, out var n) && n > 0 ? n : 0;
            minutes.Text = options.EveryMinutes.ToString(CultureInfo.CurrentCulture);
            options.Save();
            module.StartOrStopTimer();
        };
        panel.Children.Add(Labelled("Change every (minutes)", minutes));

        var perScreen = new CheckBox
        {
            Content = "A different picture on each screen",
            IsChecked = options.DifferentPerScreen,
            Margin = new Thickness(0, 12, 0, 0),
        };
        AutomationProperties.SetName(perScreen, "A different picture on each screen");
        AutomationProperties.SetHelpText(perScreen,
            "Windows' own settings make this awkward. With one screen attached it changes nothing.");
        perScreen.Checked += (_, _) => { options.DifferentPerScreen = true; options.Save(); };
        perScreen.Unchecked += (_, _) => { options.DifferentPerScreen = false; options.Save(); };
        panel.Children.Add(perScreen);

        var layout = new ComboBox { Margin = new Thickness(0, 8, 0, 0), Width = 180, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var f in Enum.GetValues<Fit>()) layout.Items.Add(f);
        layout.SelectedItem = options.Layout;
        AutomationProperties.SetName(layout, "How a picture is laid out on the screen");
        AutomationProperties.SetHelpText(layout,
            "Span stretches one picture across every screen and needs more than one.");
        layout.SelectionChanged += (_, _) =>
        {
            if (layout.SelectedItem is not Fit f) return;
            options.Layout = f;
            options.Save();
            Wallpapers.Layout = f;
        };
        panel.Children.Add(Labelled("Layout", layout));

        panel.Children.Add(count);

        void ShowCount()
        {
            var n = Pictures.In(options.Folder).Count;
            var screens = Wallpapers.Screens().Count;
            count.Text = options.Folder.Length == 0
                ? "No folder chosen, so nothing rotates. Ctrl+Alt+W does nothing until one is."
                : n == 0
                    ? "No usable pictures in that folder. The desktop reads JPEG, PNG, BMP, GIF and TIFF — not WebP or HEIC, whatever Explorer shows."
                    : $"{n} picture(s), {screens} screen(s) attached. Ctrl+Alt+W moves to the next one.";
        }

        ShowCount();
        Content = panel;
    }

    private static StackPanel Labelled(string text, UIElement control)
    {
        var box = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var label = new TextBlock { Text = text };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        box.Children.Add(label);
        box.Children.Add(control);
        return box;
    }
}
